using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Cinematics;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Presentation.Gui.Inventory;

namespace DarkSun.Presentation.Gui;

/// <summary>What a host or a screen adds to the GUI stack; every member has a default.</summary>
/// <param name="Canvas">the drawing window of a GUI window for the party screens (<see cref="IWindowCanvas"/>); the default is the stack's <see cref="GuiWindowCanvas"/></param>
/// <param name="LoadPieces">loads a picture of the interface table; the default is the stack kit's, which needs <paramref name="Parts"/></param>
/// <param name="DrawBackdrop">draws the picture behind a party screen on the working page; the default draws the backdrop picture 0x4E3C at (0x2F, 0)</param>
/// <param name="ModeButton">the word that picks the pressed button of the lower row; the default is 0</param>
/// <param name="PartyMode">the party mode word; the default is 0</param>
/// <param name="Fatal">the fatal-error exit, called with the message number; the default throws</param>
/// <param name="FlipPages">the host's page flip for a display that shows one page while drawing on another; the default does nothing (the stack draws on the shown page)</param>
/// <param name="Dac">the host's VGA palette registers (the SDL host passes its DAC); the stack loads the resource palette (PAL 1000) into it. The default is a plain 256-entry holder</param>
/// <param name="Clock">the 24 Hz-ish tick clock the highlight blink reads; the default is a clock that never moves</param>
/// <param name="Parts">the executable's data (the table of the interface pictures' resource ids); without it the default <paramref name="LoadPieces"/> fails when asked</param>
/// <param name="Objects">the archives with the object definitions and the items' bitmaps (SEGOBJEX.GFF, then the region's), for the interface table's third group and the item pictures; none means no object bitmaps</param>
public sealed record GuiStackOptions(
    Func<GuiOpenWindow, IWindowCanvas>? Canvas = null,
    Func<int, IPieceBitmap?>? LoadPieces = null,
    Action? DrawBackdrop = null,
    Func<int>? ModeButton = null,
    Func<short>? PartyMode = null,
    Action<int>? Fatal = null,
    Action? FlipPages = null,
    Func<uint>? Clock = null,
    IFadePalette? Dac = null,
    PartsData? Parts = null,
    IReadOnlyList<GffArchive>? Objects = null);

/// <summary>
/// The GUI of the original, composed over the surface layer that follows the original's drawing: the window manager, the message poll and dispatcher, the input queue, the window
/// opener and the party-screen services, with the product painters of <see cref="GuiTextPainter"/>, <see cref="GuiWidgetPainter"/> and <see cref="GuiSurfaceDrawing"/> and the
/// resources of the player's RESOURCE.GFF. A host feeds input records into <see cref="Input"/>, calls <see cref="Step"/> (or runs <see cref="Run"/>) and presents
/// <see cref="Screen"/> with <see cref="Dac"/>; it draws nothing itself.
/// </summary>
// orig: the start-up the original does once (sub_3E86B DrawContext.Initialise, the surface table, the cursor and the GUI cells) and the objects the segments 25EC, 2705, 28D1, 2BF9 and
// 2FC2 share, composed as the ported classes take them; tests: GuiStackTests
// DIVERGENCE: the original has global cells where this has objects; one stack draws on one 320 x 200 page (surface 0) that is also the shown page, so the display exchange has no page to
// flip; the text context is a field of the stack
public sealed class GuiStack : IGuiMessageSource
{
    /// <summary>The width of the screen.</summary>
    public const int ScreenWidth = Screen320.Width;

    /// <summary>The height of the screen.</summary>
    public const int ScreenHeight = Screen320.Height;

    /// <summary>The capacity of the input queue ring in bytes: 1024.</summary>
    // orig: sub_3531B (the GUI start-up, seg_2531/sub_3531B.asm 279..283) installs the GUI's queue with 2FC2:0158(buffer DS:9E9E, 0x400); the 500 bytes of InputQueue's note are the movie player's (sub_98D33)
    public const short InputCapacity = 0x400;

    private const int ScreenSurface = 0;
    private const int WorkSurface = 1;
    private const int IconKind = 1;
    private const ushort RedrawStates = 8 | 0x10;

    private GuiStack(GuiGameResources resources, GuiStackOptions options)
    {
        Resources = resources;
        Options = options;
        Surfaces = new GraphicsSurfaces(0x100, 0x4000);
        foreach (var page in new ushort[] { ScreenSurface, WorkSurface })
        {
            Surfaces.SetLeft(page, 0);
            Surfaces.SetTop(page, 0);
            Surfaces.SetRight(page, ScreenWidth - 1);
            Surfaces.SetBottom(page, ScreenHeight - 1);
        }
        Canvases = new SurfaceCanvases(Surfaces);
        Screen = new IndexedCanvas(ScreenWidth, ScreenHeight);
        Canvases.Attach(ScreenSurface, Screen);
        Canvases.Attach(WorkSurface, new IndexedCanvas(ScreenWidth, ScreenHeight));
        Painter = new SurfacePainter(Surfaces, Canvases);
        Fonts = new GuiFontSet(resources.FontImage);
        Draw = new DrawContext(Surfaces);
        if (Draw.Initialise(Fonts.Ui) != 0)
        {
            throw new InvalidOperationException("The drawing context could not make its surface.");
        }
        Drawing = new GuiSurfaceDrawing(Surfaces, Canvases, Painter);
        CursorHandlers = new GuiCursorHandlers();
        Pointer = new GuiPointerState();
        Colors = new GuiColors();
        Colors.SetStartUp();
        Cursor = new GuiCursor<GuiBitmap>(Drawing, CursorHandlers, Pointer, Colors) { Page = ScreenSurface, ShownPage = ScreenSurface, WorkPage = ScreenSurface, SinglePage = true };
        Dirty = new DisplayDirtyRegion<GuiBitmap>(Cursor, Drawing);
        var shapes = new ClippedShapeDraw<GuiBitmap>(Draw, Surfaces, Painter, Dirty);
        var bitmaps = new ClippedBitmapDraw<GuiBitmap>(Draw, Surfaces, Drawing, Dirty);
        var clippedText = new ClippedText<GuiBitmap>(Draw, Painter, Dirty);
        Engine = new TextEngine(Surfaces, Canvases);
        Glyphs = new GuiGlyphSink(Engine, Surfaces, Canvases);
        Engine.Glyphs = Glyphs;
        TextContext = new TextContext { Surface = ScreenSurface, Font = Fonts.Text };
        Text = new GuiTextPainter(Fonts, Draw, Engine, TextContext, clippedText, Glyphs, Dirty);
        // orig: the start-up sub_6AA78 stores 0xFE in DS:3C02 (the captions' ink entry) right after the colour slots of Colors.SetStartUp (exe 0x61104), before the title opens; the
        // interface reload sub_60CF5 does the same (exe 0x56856). Every label, caption and text box line of the title and the game therefore puts its ink in the glyphs' body colour
        Text.CaptionInk = GuiTextPainter.GlyphBody;
        Widgets = new GuiWidgetPainter(shapes, bitmaps, Fonts);
        Text.SelectUiFont();

        Windows = new GuiWindowList();
        KeyTarget = new GuiKeyTarget();
        Interaction = new GuiInteraction();
        ClipState = new GuiClipState(Draw);
        Clips = new GuiWindowClips(Windows, ClipState, Draw);
        ClipState.Desktop.SetToRectangle(new GuiRectangle(0, 0, ScreenWidth - 1, ScreenHeight - 1));
        Errors = new GuiErrorState();
        Highlight = new GuiEboxHighlight(Drawing, Cursor);
        Display = new DisplayExchange<GuiBitmap>(Draw, Cursor, Highlight, new SurfacePageCopy(Surfaces, Canvases), options.FlipPages ?? (() => { }));
        var drawServices = new GuiDrawServices(Draw, Cursor, Colors, Widgets, Text);
        Services = new GuiManagerServices(Windows, KeyTarget, Interaction, ClipState, Clips, drawServices, Cursor, Pointer, Highlight, Drawing, Fonts, Errors, Display, ScreenWidth - 1);
        Manager = new GuiManager(Services);
        Dispatcher = new GuiDispatcher(Windows, KeyTarget);
        Input = new InputQueue(InputCapacity);
        Poll = new GuiPoll(Manager, Services, Dispatcher, Input);
        Blink = new HighlightBlink(Highlight, Input);
        Idle = new GuiIdle(Highlight, Blink, options.Clock ?? (() => 0));
        CursorImages = new CursorSelector<GuiBitmap>(Cursor, new GuiCursorImages(resources, () => Inventory?.Objects));
        ControlPainter = new ControlWidgets(this);
        var build = new GuiWindowBuildServices(resources, resources, Fonts, ControlPainter, Errors, Dispatcher, ScreenWidth - 1, ScreenHeight - 1);
        Opener = new WindowOpener<GuiBitmap>(CursorImages, resources, Windows, build, Manager, Errors, options.Fatal);
        Inventory = new GuiInventoryKit(this, options);
        Screens = new ScreenOpenServices(Manager, Services, Dispatcher, Input, Display, OpenWindow,
            options.Canvas ?? (window => Inventory.Canvas(window)),
            SetInputMode, (resource, kind) => CursorImages.Select(resource, kind),
            // orig: sub_70E80(0x4E3C, 0x2F): the spell and effect screens' openers draw the backdrop picture 0x4E3C at (0x2F, 0) first, as the statistics opener does (GuiCharacterScreens);
            // the screen witness of oracle/contracts/sweeps/screens/cr16-screen-statistics-key-e-x4 shows its flames around the EFFECTS title
            options.DrawBackdrop ?? (() => Inventory.DrawPicture(ScreenBackdrop, 0, ScreenBackdropX, 0)),
            options.LoadPieces ?? Inventory.LoadPiece,
            () => Display.Enabled = 1, options.ModeButton ?? (() => SelectedMember?.Invoke() ?? 0), options.PartyMode ?? (() => 0), options.Fatal);
        Dac = options.Dac ?? new PaletteRegisters();
        UsePalette(Palette.ResourcePaletteId);
        MessageSource = new PolledMessages(this);
        CursorImages.Select(GuiCursorResource.Default, IconKind);
        Cursor.DefaultBitmap = Cursor.Bitmap;
    }

    // the party screens' backdrop picture and its x (sub_70E80's arguments in sub_8F535 and sub_866C7)
    private const int ScreenBackdrop = 0x4E3C, ScreenBackdropX = 0x2F;

    /// <summary>Composes the stack over a game's resources.</summary>
    /// <param name="resources">RESOURCE.GFF</param>
    /// <param name="options">what the host or a screen adds</param>
    public static GuiStack Create(GuiGameResources resources, GuiStackOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(resources);
        return new GuiStack(resources, options ?? new GuiStackOptions());
    }

    /// <summary>The resources.</summary>
    public GuiGameResources Resources { get; }

    /// <summary>The options the stack was made with.</summary>
    public GuiStackOptions Options { get; }

    /// <summary>The surface table: surface 0 is the screen, 1 the working page.</summary>
    public GraphicsSurfaces Surfaces { get; }

    /// <summary>The pixels behind the surfaces.</summary>
    public SurfaceCanvases Canvases { get; }

    /// <summary>The screen: the pixels of surface 0, as palette indices. A host presents this with <see cref="Dac"/>.</summary>
    public IndexedCanvas Screen { get; }

    /// <summary>The VGA palette registers the screen is shown with (6-bit components); the resource palette (PAL 1000) until a screen sets another.</summary>
    public IFadePalette Dac { get; }

    /// <summary>Loads a PAL resource of RESOURCE.GFF into the palette registers.</summary>
    /// <param name="id">the PAL resource id</param>
    // orig: sub_6BD9C exe 0x6224C; DIVERGENCE: a missing PAL throws, the original writes nothing
    public void UsePalette(int id)
    {
        var palette = Palette.Read(Resources.Chunk("PAL ", id) ?? throw new InvalidDataException($"RESOURCE.GFF has no PAL {id}."));
        for (var index = 0; index < Palette.Colors; index++)
        {
            Dac.Write(index, palette[index].Red, palette[index].Green, palette[index].Blue);
        }
    }

    /// <summary>The palette registers as a palette.</summary>
    public Palette CurrentPalette()
    {
        var bytes = new byte[Palette.Size];
        for (var index = 0; index < Palette.Colors; index++)
        {
            var (red, green, blue) = Dac.Read(index);
            (bytes[3 * index], bytes[3 * index + 1], bytes[3 * index + 2]) = (red, green, blue);
        }
        return Palette.Read(bytes);
    }

    /// <summary>The pixel, fill and exclusive-or primitives.</summary>
    public SurfacePainter Painter { get; }

    /// <summary>The UI font.</summary>
    public GuiFontSet Fonts { get; }

    /// <summary>The drawing context: clip list, origin and draw surface.</summary>
    public DrawContext Draw { get; }

    /// <summary>The raw surface drawing: the blit, fill and exclusive-or.</summary>
    public GuiSurfaceDrawing Drawing { get; }

    /// <summary>The cursor handlers of the controls that draw their own drag picture.</summary>
    public GuiCursorHandlers CursorHandlers { get; }

    /// <summary>The pointer selection state.</summary>
    public GuiPointerState Pointer { get; }

    /// <summary>The ten palette indices the widgets paint with.</summary>
    public GuiColors Colors { get; }

    /// <summary>The software cursor.</summary>
    public GuiCursor<GuiBitmap> Cursor { get; }

    /// <summary>The dirty rectangle of the display exchange.</summary>
    public DisplayDirtyRegion<GuiBitmap> Dirty { get; }

    /// <summary>The text engine whose active context the window text draws with.</summary>
    public TextEngine Engine { get; }

    /// <summary>The glyph draw the engine prints through.</summary>
    public GuiGlyphSink Glyphs { get; }

    /// <summary>The text context of the window text.</summary>
    public TextContext TextContext { get; }

    /// <summary>The caption and window text painter.</summary>
    public GuiTextPainter Text { get; }

    /// <summary>The widget painter.</summary>
    public GuiWidgetPainter Widgets { get; }

    /// <summary>The open windows.</summary>
    public GuiWindowList Windows { get; }

    /// <summary>The window of the last matched shortcut.</summary>
    public GuiKeyTarget KeyTarget { get; }

    /// <summary>What is under the pointer, the open menu and the GUI flag word.</summary>
    public GuiInteraction Interaction { get; }

    /// <summary>The saved drawing state.</summary>
    public GuiClipState ClipState { get; }

    /// <summary>The pass that works out what each window shows.</summary>
    public GuiWindowClips Clips { get; }

    /// <summary>The GUI error state.</summary>
    public GuiErrorState Errors { get; }

    /// <summary>The highlight of the text box that has the keyboard.</summary>
    public GuiEboxHighlight Highlight { get; }

    /// <summary>The display exchange.</summary>
    public DisplayExchange<GuiBitmap> Display { get; }

    /// <summary>The host's wait for a number of vertical retraces (70 a second); none: no wait (a hidden run).</summary>
    // orig: sub_70F38 (ovl_170: n times sub_1C274, the retrace wait)
    public Action<int>? WaitRetraces { get; set; }

    /// <summary>Takes the party screen window that is up (DS:11A4), or none when it closes: the popups show it again when they close (GuiInterface wires it to its PopupWindows).</summary>
    // orig: DS:11A4 is set by the openers sub_7536B (exe 0x6C25C) and sub_916D2 (exe 0x8A515) and cleared by their closers (exe 0x6C692, 0x8A7D4); sub_5F861 and sub_5FE89 show it
    // (sub_364D8) when they take their popup down
    public Action<GuiOpenWindow?>? ScreenWindowChanged { get; set; }

    /// <summary>
    /// Runs <paramref name="draw"/> with the software cursor off the page: erased before, its erase and draw locked during, drawn again after. The original draws its windows on the work page
    /// and shows them by flipping pages, so its cursor never lies under what a window's paint hooks draw; on the stack's one page the nested erase and draw pairs of the drawing (a show, its
    /// buttons, a paint hook choosing a cursor) would save the half-drawn page under the cursor and put it back later over what was drawn since.
    /// </summary>
    // DIVERGENCE: the cursor is erased and drawn once around the drawing instead of inside it (the one-page host; the text windows do the same, GuiTextWindow)
    public void WithoutCursor(Action draw)
    {
        Cursor.Erase();
        var (eraseLock, drawLock) = (Cursor.EraseLocked, Cursor.DrawLocked);
        (Cursor.EraseLocked, Cursor.DrawLocked) = (1, 1);
        try
        {
            draw();
        }
        finally
        {
            (Cursor.EraseLocked, Cursor.DrawLocked) = (eraseLock, drawLock);
        }
        Cursor.Draw();
    }

    /// <summary>
    /// Runs a drawing that may lie under the software cursor: with the cursor on the page it is drawn as <see cref="WithoutCursor"/> draws (the cursor erased before, drawn again after, so
    /// that the pixels it saves are the new ones); a cursor that is off the page stays off. The original draws such pictures on the work page and carries the rectangle over to the shown page
    /// with the cursor drawn into the copy (sub_3F440, after the frame of sub_78AC0) or flips the pages (sub_284FD), so its cursor never saves pixels that a later drawing changes. On the
    /// stack's one page a picture drawn over the cursor's rectangle was put back to what it was by the cursor's next erase, which brings back the pixels saved before the drawing
    /// (GitHub issue #15: the hover frames of the inventory cells left pieces of their rectangle around the cells the held item's cursor had passed over)
    /// </summary>
    // DIVERGENCE: the one-page host (see WithoutCursor)
    public void UnderCursor(Action draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        if (Cursor.OnPage)
        {
            WithoutCursor(draw);
        }
        else
        {
            draw();
        }
    }

    /// <summary>Shows the page, then waits for a number of retraces: the pause of a button flash or of a label left on the screen.</summary>
    // orig: sub_70F38 exe 0x67948 (ovl_170/sub_70f38.c), after the page shown (sub_284FD)
    public void Delay(int retraces)
    {
        Display.Present();
        WaitRetraces?.Invoke(retraces);
    }

    /// <summary>What the manager works through.</summary>
    public GuiManagerServices Services { get; }

    /// <summary>The selected member (3781:0369) the party screens press in their lower row when the options give no ModeButton; the world's, once one is attached; none: 0.</summary>
    public Func<int>? SelectedMember { get; set; }

    /// <summary>The window manager.</summary>
    public GuiManager Manager { get; }

    /// <summary>The message dispatcher.</summary>
    public GuiDispatcher Dispatcher { get; }

    /// <summary>The input queue the host appends the keyboard and mouse driver records to.</summary>
    public InputQueue Input { get; }

    /// <summary>The message poll.</summary>
    public GuiPoll Poll { get; }

    /// <summary>The caret blink timer.</summary>
    public HighlightBlink Blink { get; }

    /// <summary>The idle tick (the caret blink).</summary>
    public GuiIdle Idle { get; }

    /// <summary>The cursor image selector.</summary>
    public CursorSelector<GuiBitmap> CursorImages { get; }

    /// <summary>The initialiser and draw of the AFPM controls.</summary>
    public IGuiControlPainter ControlPainter { get; }

    /// <summary>The window opener.</summary>
    public WindowOpener<GuiBitmap> Opener { get; }

    /// <summary>The seams the party screens draw through: the window canvas, the interface pictures, the slider bar's surfaces, the item details host and the string dialog's window.</summary>
    public GuiInventoryKit Inventory { get; }

    /// <summary>The services of the party screens' openers.</summary>
    public ScreenOpenServices Screens { get; }

    /// <summary>The message source of the modal loops: the poll, one message at a time.</summary>
    public IGuiMessageSource MessageSource { get; }

    /// <summary>Opens a window of a WIND template at a position and shows it.</summary>
    /// <param name="template">the WIND resource id</param>
    /// <param name="x">the window's left edge</param>
    /// <param name="y">the window's top edge</param>
    /// <param name="callback">the window's message callback, or null</param>
    /// <returns>the window</returns>
    // orig: sub_6BCD2 exe 0x62182 (WindowOpener.Open)
    // DIVERGENCE: a button whose state changes after the window is shown is drawn again here (the next paragraph), which the rewrite's GuiControls.SetState leaves to its host
    public GuiOpenWindow? OpenWindow(int template, int x, int y, Func<GuiMessage, int>? callback = null)
    {
        var window = Opener.Open(template, x, y, callback);
        if (window is not null)
        {
            // orig: button_set_state sub_3A8EA exe 0x2FCEA: after the state change, when the window's state flags hold 8 or 0x10 the control is drawn again (the near routine 0x426, mode 2)
            window.Controls.StateChanged = (id, _) =>
            {
                if ((window.Flags & RedrawStates) != 0)
                {
                    Manager.DrawButton(window.Controls, id, GuiControls.RedrawMode);
                }
            };
        }
        return window;
    }

    /// <summary>Draws a button again after its state changed, when its window is shown: in the window's own clip and origin.</summary>
    /// <param name="window">the window the button is in</param>
    /// <param name="control">the button's control id</param>
    // the redraw a shown window does after a button's state changed (see OpenWindow, which does it for every window it opens)
    public void RedrawShownButton(GuiOpenWindow window, int control)
    {
        if ((window.Flags & GuiOpenWindow.ShownFlags) != 0 && window.Controls.Button(control) is { } button)
        {
            var draw = Services.Draw;
            var saved = new SavedDrawContext();
            draw.Context.Save(saved);
            draw.Context.LoadClip(window.Clip);
            draw.Context.SetOrigin(window.X, window.Y);
            window.Controls.DrawButton(button, GuiControls.RedrawMode, Interaction.Target as GuiControlRecord, draw);
            draw.Context.Restore(saved);
        }
    }

    /// <summary>Sets the input mode: the colours the interface paints with and the colour of the font's body.</summary>
    /// <param name="mode">the input mode (0 to 6)</param>
    // orig: sub_29D26 exe 0x1F126 (InterfaceModes.Apply)
    public void SetInputMode(int mode)
    {
        TextContext.Font = Fonts.Text;
        InterfaceModes.Apply(mode, Colors, TextContext);
        Fonts.Adopt(TextContext.Font!);
        TextContext.Font = Fonts.Text;
    }

    /// <summary>Polls one message and dispatches it, then lets the display exchange show what it drew.</summary>
    /// <returns>the dispatcher's answer</returns>
    // orig: gui_poll_message sub_35C75 exe 0x2B075 and the dispatch wrapper sub_35A17 exe 0x2AE17 (the body of the loop of gui_run sub_3595C)
    public int Step()
    {
        Poll.Poll(null, out var message);
        return Dispatcher.DispatchAndPresent(message, Display);
    }

    /// <summary>Runs the GUI loop (<see cref="GuiRun"/>) until a window callback or the stop bit ends it.</summary>
    /// <param name="mode">1 to loop, 2 to start only</param>
    /// <param name="pointer">the host's mouse position</param>
    public int Run(int mode, Func<(int X, int Y)> pointer) => new GuiRun(Services, Dispatcher, MessageSource, pointer).Run(mode);

    /// <summary>The screen as 0xAARRGGBB words, with the palette registers (6-bit to 8-bit as the VGA DAC shows it).</summary>
    public uint[] RenderArgb() => Screen.ToArgb(CurrentPalette());

    // the poll as the modal loops' message source
    private sealed class PolledMessages(GuiStack stack) : IGuiMessageSource
    {
        public GuiMessage Next()
        {
            stack.Poll.Poll(null, out var message);
            return message;
        }
    }

    // the widget code behind the AFPM controls: the initialiser loads the control's pictures and the draw is the control frame draw
    private sealed class ControlWidgets(GuiStack stack) : IGuiControlPainter
    {
        public bool Initialize(GuiControlRecord control) =>
            control.Callback is GuiOpenWindow window && window.Controls.InitializeBitmaps(control, stack.Resources, stack.Errors) != 0;

        public bool Draw(GuiControlRecord control, int mode) =>
            control.Callback is GuiOpenWindow window && window.Controls.DrawFrame(control, mode, stack.Colors, stack.Widgets, stack.Text) != 0;
    }

    /// <inheritdoc />
    public GuiMessage Next() => MessageSource.Next();

    // the default palette registers: 256 six-bit entries
    private sealed class PaletteRegisters : IFadePalette
    {
        private readonly (byte, byte, byte)[] _colors = new (byte, byte, byte)[Palette.Colors];

        public (byte Red, byte Green, byte Blue) Read(int index) => _colors[index & 0xFF];

        public void Write(int index, byte red, byte green, byte blue) => _colors[index & 0xFF] = ((byte)(red & 0x3F), (byte)(green & 0x3F), (byte)(blue & 0x3F));

        public void WaitRetrace()
        {
        }
    }
}
