using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>A software cursor with the page and mouse cells of the pointer routines; it records its calls.</summary>
internal sealed class MouseCursorRig(List<string> log) : IGuiMouseCursor
{
    public short Page { get; set; } = 3;

    public short PageFlipping { get; set; }

    public short ShownPage { get; set; }

    public short WorkPage { get; set; }

    public short RedrawPending { get; set; }

    public short X { get; set; }

    public short Y { get; set; }

    public short MouseX { get; set; }

    public short MouseY { get; set; }

    public void Draw() => log.Add("cursor-draw");

    public void Erase() => log.Add("cursor-erase");

    public void DrawIfPagesAgree() => log.Add("cursor-draw-agree");

    public void EraseIfPagesAgree() => log.Add("cursor-erase-agree");

    public void RepaintPageFlipped() => log.Add("cursor-repaint");
}

/// <summary>A display that counts its exchanges.</summary>
internal sealed class LoggingDisplay(List<string> log) : IGuiDisplay
{
    public void Present() => log.Add("present");
}

/// <summary>The services of the GUI manager over one shared log.</summary>
internal sealed class ManagerRig
{
    public ManagerRig()
    {
        Recorder = new WidgetRecorder();
        Log = Recorder.Calls;
        Windows = new GuiWindowList();
        KeyTarget = new GuiKeyTarget();
        Interaction = new GuiInteraction();
        Context = new FakeDrawContext(Log);
        ClipState = new GuiClipState(Context);
        ClipState.Desktop.SetToRectangle(new GuiRectangle(0, 0, 319, 199));
        Clips = new GuiWindowClips(Windows, ClipState, Context);
        Cursor = new MouseCursorRig(Log);
        Colors = WidgetRecorder.Colors();
        Draw = new GuiDrawServices(Context, Cursor, Colors, Recorder, Recorder);
        Surfaces = new LoggingSurfaces(Log);
        Highlight = new GuiEboxHighlight(Surfaces, Cursor);
        Errors = new GuiErrorState();
        Pointer = new GuiPointerState();
        Display = new LoggingDisplay(Log);
        Font = new FixedFont(9, 5);
        Manager = new GuiManager(new GuiManagerServices(Windows, KeyTarget, Interaction, ClipState, Clips, Draw, Cursor, Pointer, Highlight, Surfaces, Font, Errors, Display, 319));
    }

    public WidgetRecorder Recorder { get; }

    public List<string> Log { get; }

    public GuiWindowList Windows { get; }

    public GuiKeyTarget KeyTarget { get; }

    public GuiInteraction Interaction { get; }

    public FakeDrawContext Context { get; }

    public GuiClipState ClipState { get; }

    public GuiWindowClips Clips { get; }

    public MouseCursorRig Cursor { get; }

    public GuiColors Colors { get; }

    public GuiDrawServices Draw { get; }

    public LoggingSurfaces Surfaces { get; }

    public GuiEboxHighlight Highlight { get; }

    public GuiErrorState Errors { get; }

    public GuiPointerState Pointer { get; }

    public LoggingDisplay Display { get; }

    public FixedFont Font { get; }

    public GuiManager Manager { get; }

    /// <summary>A window at a position whose frame is (0, 0, width - 1, height - 1) and whose clip is the screen; it is added at the end of the window list.</summary>
    public GuiOpenWindow AddWindow(int x, int y, int width, int height, ushort flags = 0, params GuiControlRecord[] controls)
    {
        var window = new GuiOpenWindow(new GuiControls(controls)) { X = x, Y = y, Frame = new GuiRectangle(0, 0, width - 1, height - 1), Flags = flags, Id = (uint)(Windows.Windows.Count + 1) };
        window.Body = new GuiControlRecord("WIND", 0, 0, 0, width, height);
        window.Clip.SetToRectangle(new GuiRectangle(x, y, x + width - 1, y + height - 1));
        foreach (var control in controls)
        {
            window.Controls.Update(control, c => c with { Callback = window });
        }
        Windows.Windows.Add(window);
        return window;
    }

    /// <summary>A button entry of a window for the button of the control list with that id.</summary>
    public static GuiWindowEntry ButtonEntry(GuiOpenWindow window, int id)
    {
        var entry = new GuiWindowEntry("BUTN", (uint)id) { Resource = window.Controls.Find("BUTN", id) };
        window.Entries.Add(entry);
        return entry;
    }
}
