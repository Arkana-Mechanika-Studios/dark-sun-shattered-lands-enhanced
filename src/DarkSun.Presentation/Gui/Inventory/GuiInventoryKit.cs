using System.Runtime.CompilerServices;
using DarkSun.Content.Gff;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Presentation.Gui.Inventory;

/// <summary>
/// The product implementations of the seams the party screens draw through, over one GUI stack: the window canvas of an open window, the interface table's pictures, the slider bar's
/// sub-surfaces, the item details host and the string dialog's window. The stack makes one kit; its canvas and picture loader are the defaults of
/// <see cref="GuiStackOptions.Canvas"/> and <see cref="GuiStackOptions.LoadPieces"/>.
/// </summary>
// orig: the interface routines' primitives (see GuiWindowCanvas, GuiPieceBitmap, GuiBarSurfaces, GuiItemDetailsHost, GuiStringDialogWindow) and the interface picture table sub_7BAB7 exe 0x72DC7
// (PieceBitmapTable) over the stack's RESOURCE.GFF and the object archives; tests: GuiInventoryCanvasTests
// DIVERGENCE: the original loads the table of 46 pictures into a scratch file once per screen; the kit loads it on first use and keeps the decoded bitmaps
public sealed class GuiInventoryKit
{
    private readonly GuiStackOptions _options;
    private readonly ConditionalWeakTable<GuiOpenWindow, GuiWindowCanvas> _canvases = [];
    private PreloadedPieceBitmaps? _table;
    private PieceBitmaps? _pieces;

    internal GuiInventoryKit(GuiStack stack, GuiStackOptions options)
    {
        Stack = stack;
        _options = options;
        Parts = options.Parts;
        Objects = options.Objects ?? [];
        Resources = new GuiPieceResources(this);
        Bars = new GuiBarSurfaces(this);
        stack.Manager.NotificationHandlers = Handles.Resolve;
    }

    /// <summary>The stack the kit draws on.</summary>
    public GuiStack Stack { get; }

    /// <summary>The interface text colour and shade (DS:326E, DS:3270).</summary>
    public InterfaceColours Colours { get; } = new();

    /// <summary>The page the interface routines draw on (their "surface 1": the screen of the stack).</summary>
    public short Page => Stack.Cursor.Page;

    /// <summary>The BMP resources of the interface (the <see cref="IPieceBitmapResources"/> of the money bar, the slider bar and the screens).</summary>
    public GuiPieceResources Resources { get; }

    /// <summary>The executable's data the interface table is read from (<see cref="GuiStackOptions.Parts"/>, or what <see cref="UseGameData"/> gave).</summary>
    public PartsData? Parts { get; private set; }

    /// <summary>The archives with the object definitions and the items' bitmaps (<see cref="GuiStackOptions.Objects"/>, or what <see cref="UseGameData"/> gave).</summary>
    public IReadOnlyList<GffArchive> Objects { get; private set; }

    /// <summary>Gives the kit the data of the game a host loaded after it made the stack (the stack of a host session is made before any game is).</summary>
    /// <param name="parts">the executable's data</param>
    /// <param name="objects">the object archives</param>
    // DIVERGENCE: the original has one game and one interface table; a host that makes its stack before it loads a game hands the data over here, and the table is loaded again
    public void UseGameData(PartsData parts, IReadOnlyList<GffArchive> objects)
    {
        Parts = parts ?? throw new ArgumentNullException(nameof(parts));
        Objects = objects ?? throw new ArgumentNullException(nameof(objects));
        (_table, _pieces) = (null, null);
    }

    /// <summary>The routines the controls' user fields designate; the stack's window manager resolves its notifications through it (<see cref="GuiManager.NotificationHandlers"/>).</summary>
    public GuiHandleTable Handles { get; } = new();

    /// <summary>The sub-surfaces of the slider bar.</summary>
    public GuiBarSurfaces Bars { get; }

    /// <summary>The canvas of an open window (the same one each time).</summary>
    /// <param name="window">the window</param>
    public GuiWindowCanvas Canvas(GuiOpenWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return _canvases.GetValue(window, key => new GuiWindowCanvas(this, key));
    }

    /// <summary>The interface's table of 46 pictures; needs the executable's data (<see cref="GuiStackOptions.Parts"/>).</summary>
    public PieceBitmaps Pieces => _pieces ??= new PieceBitmaps(Table());

    /// <summary>Loads a picture of the interface table by its index (the <see cref="GuiStackOptions.LoadPieces"/> default).</summary>
    /// <param name="index">the table index (0..45)</param>
    /// <returns>the bitmap, or null for an index outside the table or a picture that cannot be read</returns>
    // orig: PieceBitmaps.Load (sub_7BD24 exe 0x73034)
    public IPieceBitmap? LoadPiece(int index) => Pieces.Load(index);

    /// <summary>The item details host of a world.</summary>
    // orig: the user field 0x8B2B0 of the details controls designates sub_92390; the kit's handle table resolves it to the world's item use
    public GuiItemDetailsHost Details(GameWorld world)
    {
        var host = new GuiItemDetailsHost(this, world);
        host.RegisterHandle();
        return host;
    }

    /// <summary>The string dialog's window.</summary>
    /// <param name="window">the dialog's open window</param>
    /// <param name="forward">the text window's own handler, or null</param>
    public GuiStringDialogWindow StringDialog(GuiOpenWindow window, Func<GuiMessage, int>? forward = null) => new(this, window, forward);

    /// <summary>Draws a BMP resource centred on a point, or at it, on the page.</summary>
    /// <param name="id">the BMP resource</param>
    /// <param name="mode">the centring mode (<see cref="CentredBitmap"/>)</param>
    /// <param name="x">the point's x</param>
    /// <param name="y">the point's y</param>
    // orig: sub_70E80 exe 0x67890 (CentredBitmap.Draw): mode 1 puts the left at ((x - width) >> 1) + 1, mode 2 the top at ((y - height) >> 1) + 1, mode 3 both; nothing is drawn for a missing resource
    // C: the point is two 16-bit words and the centring is done in 16 bits
    public void DrawPicture(int id, int mode, int x, int y)
    {
        if (Resources.ReadBitmap(id, false) is not { } picture || picture.Width(0) < 0)
        {
            return;
        }
        var (px, py) = ((short)x, (short)y);
        if (mode is CentredBitmap.CentreX or CentredBitmap.CentreBoth)
        {
            px = Centre(px, picture.Width(0));
        }
        if (mode is CentredBitmap.CentreY or CentredBitmap.CentreBoth)
        {
            py = Centre(py, picture.Height(0));
        }
        picture.Draw(px, py, 0);
    }

    /// <summary>Shows what was drawn: the display exchange (a request when <paramref name="force"/> is set).</summary>
    /// <param name="force">whether the redraw is asked for first</param>
    // orig: sub_284FD exe 0x1D8FD (replaced.csv: the host's present)
    public void Refresh(bool force)
    {
        if (force)
        {
            Stack.Cursor.RedrawPending = 1;
        }
        Stack.Display.Present();
    }

    private PreloadedPieceBitmaps Table() =>
        _table ??= new PieceBitmapTable(Parts
            ?? throw new NotSupportedException("The interface pictures need the executable's data (GuiStackOptions.Parts).")).Load(Resources);

    private static short Centre(short at, int size) => (short)(((ushort)(at - (ushort)size) >> 1) + 1);
}
