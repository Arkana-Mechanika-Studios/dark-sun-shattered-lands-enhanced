namespace DarkSun.Core.Frontend;

/// <summary>The resource reader the window builder loads its entries through: a resource by tag and id.</summary>
// the routine it stands for: vm_resource_get sub_34A33 exe 0x29E33 (GameResources.Read; the size out-pointer is always null here)
public interface IGuiWindowResources
{
    /// <summary>Reads a control resource of a window: a <see cref="GuiControlRecord"/> for BUTN and AFPM, a <see cref="GuiEboxResource"/> for EBOX, a <see cref="GuiMenu"/> for MENU or a <see cref="GuiAcceleratorTable"/> for ACCL. Null when the game has none.</summary>
    object? Read(string tag, uint id);
}

/// <summary>An EBOX resource: the text box and the control record (flags, draw flags and rectangle) that the original keeps inside the box record.</summary>
/// <param name="Box">the text box</param>
/// <param name="Control">its control record, which the builder adds to the window's controls</param>
public sealed record GuiEboxResource(GuiEbox Box, GuiControlRecord Control);

/// <summary>What the window builder works through.</summary>
/// <param name="Loader">the resource reader</param>
/// <param name="Resources">the picture loader and recolour gate</param>
/// <param name="Metrics">the measures of the GUI font and pictures</param>
/// <param name="ControlPainter">the widget initialiser the AFPM controls are placed through</param>
/// <param name="Errors">the GUI error state</param>
/// <param name="Dispatcher">the message dispatcher, whose global handler a new window starts with</param>
/// <param name="ScreenRight">the right edge of the screen (DS:D2A1F5)</param>
/// <param name="ScreenBottom">the bottom edge of the screen (DS:7DC9C6)</param>
public sealed record GuiWindowBuildServices(IGuiWindowResources Loader, IGuiResources Resources, IGuiMenuMetrics Metrics, IGuiControlPainter ControlPainter, GuiErrorState Errors,
    GuiDispatcher Dispatcher, int ScreenRight, int ScreenBottom);

public sealed partial class GuiWindowList
{
    /// <summary>The error code of a window that does not fit on the screen (the value the builder stores at DS:9DDA).</summary>
    public const int WindowTooLargeCode = 0x1A;

    private const ushort StateMask = 0xFFE0;
    private const ushort OpenState = 2;
    private const ushort HotkeysFlag = GuiOpenWindow.HotkeysFlag;
    private const ushort AcceleratorsFlag = GuiOpenWindow.AcceleratorsFlag;
    private const ushort SecondColorsFlag = GuiControls.AltColorsFlag;

    /// <summary>
    /// Builds a window at a position: it is put at the head of the list, given its position and rectangle, and its own picture is loaded; then every entry of its template is loaded
    /// by tag and id and set up by its kind (accelerators set a window flag, AFPM controls are placed, buttons are initialised, menus are laid out, text boxes are created).
    /// The window ends in state 2 with the global handler as its message callback and no other callbacks.
    /// </summary>
    /// <param name="window">the window, with its entries and its own control sub-record (<see cref="GuiOpenWindow.Body"/>)</param>
    /// <param name="x">the window's origin x</param>
    /// <param name="y">the window's origin y</param>
    /// <param name="services">the readers, painters and screen size</param>
    /// <returns>0, or -1 when the window does not fit, a resource is missing, or a control could not be set up (the window stays in the list as far as it was built)</returns>
    // orig: window control builder sub_3617E exe 0x2B57E asm (the five-entry tag table after the code); tests: GuiWindowBuildTests
    // C: the window fits when the screen's right edge plus one is not below x + the window's width and the bottom edge plus one not below y + its height (unsigned 16-bit compares);
    // otherwise the error code is 0x1A. The window is linked in front of the earlier windows, its origin is set, its rectangle is (0, 0, width, height) as the sub-record gives them
    // and its own pictures are loaded (a failure ends the build there). The entries are loaded in order; an entry that cannot be read ends the build with the message of the tag's four
    // characters, a space and the id as an unsigned word. The kinds: ACCL sets window flag 0x80; AFPM is placed at the entry's position; BUTN is initialised there, takes the
    // second colour flag (0x2000) when the window's draw flag 2 is set and the button's draw flag 1 is not, and a button with a hotkey sets window flag 0x40; MENU is laid out in the
    // entry's rectangle, takes the window as its owner and stores its bounds in the entry; EBOX is created at the entry's position and stores its text area in the entry. At the end the window's state (the
    // low five flag bits) becomes 2 and its callbacks are the global handler, none and none.
    // DIVERGENCE: the text context (gfx_set_text_context with DS:A067) is the per-renderer font selection of replaced.csv and is not made; the call before each message (sub_35944) only
    // checks the stack (replaced.csv). The resources are objects: the builder adds the loaded control records to the window's control list, the menus and accelerator tables to its lists.
    public int Build(GuiOpenWindow window, int x, int y, GuiWindowBuildServices services)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(services);
        var errors = services.Errors;
        var tooWide = (ushort)(services.ScreenRight + 1) < (ushort)(x + window.Body.Width);
        var tooTall = (ushort)(services.ScreenBottom + 1) < (ushort)(y + window.Body.Height);
        if (tooWide || tooTall)
        {
            errors.Code = WindowTooLargeCode;
            return -1;
        }
        Windows.Insert(0, window);
        window.X = (short)x;
        window.Y = (short)y;
        window.Frame = GuiRectangles.Set(0, 0, window.Body.Width, window.Body.Height);
        var result = GuiControls.InitializeBitmaps(window.Body, services.Resources, errors, out var body);
        window.Body = body;
        if (result != 0)
        {
            return -1;
        }
        foreach (var entry in window.Entries)
        {
            entry.Resource = services.Loader.Read(entry.Tag, entry.Id);
            if (entry.Resource is null)
            {
                errors.Message = $"{entry.Tag} {(ushort)entry.Id}";
                return -1;
            }
            if (BuildEntry(window, entry, services) != 0)
            {
                return -1;
            }
        }
        window.Flags = (ushort)((window.Flags & StateMask) | OpenState);
        window.MessageCallback = services.Dispatcher.GlobalHandler;
        window.AfterControlsCallback = null;
        window.BeforeControlsCallback = null;
        return 0;
    }

    // one entry, by its kind
    private static int BuildEntry(GuiOpenWindow window, GuiWindowEntry entry, GuiWindowBuildServices services)
    {
        switch (entry.Tag)
        {
            case "ACCL":
                window.Accelerators.Add((GuiAcceleratorTable)entry.Resource!);
                window.Flags |= AcceleratorsFlag;
                return 0;
            case GuiControlTag.Apfm:
                var afpm = AddControl(window, (GuiControlRecord)entry.Resource!);
                return window.Controls.Place(afpm, window, entry.Left, entry.Top, services.ControlPainter) == -1 ? -1 : 0;
            case GuiControlTag.Button:
                var button = AddControl(window, (GuiControlRecord)entry.Resource!);
                if (window.Controls.InitializeButton(button, window, entry.Left, entry.Top, services.Resources, services.Metrics, services.Errors) == -1)
                {
                    return -1;
                }
                button = window.Controls.Find(button.Tag, button.Id)!;
                if ((window.Body.DrawFlags & GuiControls.InsetFlag) != 0 && (button.DrawFlags & GuiControls.FrameFlag) == 0)
                {
                    button = window.Controls.Update(button, c => c with { Flags = (ushort)(c.Flags | SecondColorsFlag) });
                }
                if (button.Hotkey != 0)
                {
                    window.Flags |= HotkeysFlag;
                }
                return 0;
            case GuiControlTag.Menu:
                var menu = (GuiMenu)entry.Resource!;
                if (menu.Layout(window, entry.Left, entry.Top, entry.Right, entry.Bottom, services.Metrics, services.Resources, services.Errors) == -1)
                {
                    return -1;
                }
                menu.Owner = window;
                window.Menus.Add(menu);
                entry.Result = menu.Bounds;
                return 0;
            case GuiControlTag.Ebox:
                var resource = (GuiEboxResource)entry.Resource!;
                AddControl(window, resource.Control);
                resource.Box.ControlId = resource.Control.Id;
                entry.Resource = resource.Box;
                if (resource.Box.Create(window, entry.Left, entry.Top, services.Resources, services.Errors) == -1)
                {
                    return -1;
                }
                entry.Result = resource.Box.TextArea;
                return 0;
            default:
                return 0;
        }
    }

    // the window's control list takes the record unless it is there already
    private static GuiControlRecord AddControl(GuiOpenWindow window, GuiControlRecord record)
    {
        if (!window.Controls.All.Any(c => ReferenceEquals(c, record)))
        {
            window.Controls.Add(record);
        }
        return record;
    }
}
