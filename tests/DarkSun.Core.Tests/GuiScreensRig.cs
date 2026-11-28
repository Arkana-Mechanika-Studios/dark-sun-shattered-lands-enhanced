using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>A drawing context that keeps its clip list, origin and draw surface and records the calls the widget routines make on it.</summary>
internal sealed class FakeDrawContext(List<string> log) : IGuiDrawContext
{
    public GuiRegion Clip { get; } = new();

    public (short X, short Y) Origin { get; set; }

    public short DrawSurface { get; set; } = 1;

    /// <summary>The rectangles of every clip list that was loaded, in order.</summary>
    public List<GuiRectangle[]> LoadedClips { get; } = [];

    public int LoadClip(GuiRegion? list)
    {
        log.Add("load-clip");
        if (list is not null)
        {
            LoadedClips.Add([.. Enumerable.Range(0, list.Count).Select(i => list[i])]);
        }
        GuiRegion.Copy(list, Clip);
        return 0;
    }

    public int StoreClip(GuiRegion? list)
    {
        log.Add("store-clip");
        GuiRegion.Copy(Clip, list);
        return 0;
    }

    public void SetOrigin(int x, int y)
    {
        log.Add($"origin {x},{y}");
        Origin = ((short)x, (short)y);
    }

    public (short X, short Y) GetOrigin() => Origin;

    public int Save(SavedDrawContext window)
    {
        log.Add("save");
        GuiRegion.Copy(Clip, window.Clip);
        (window.OriginX, window.OriginY) = Origin;
        return 0;
    }

    public int Restore(SavedDrawContext window)
    {
        log.Add("restore");
        GuiRegion.Copy(window.Clip, Clip);
        Origin = (window.OriginX, window.OriginY);
        return 0;
    }
}

/// <summary>A software cursor that records its calls.</summary>
internal sealed class LoggingCursor(List<string> log) : IGuiCursor
{
    public void Draw() => log.Add("cursor-draw");

    public void Erase() => log.Add("cursor-erase");

    public void DrawIfPagesAgree() => log.Add("cursor-draw-agree");

    public void EraseIfPagesAgree() => log.Add("cursor-erase-agree");
}

/// <summary>The surface operations of the highlight, recorded; handles are numbered from 5.</summary>
internal sealed class LoggingSurfaces(List<string> log) : IGuiSurfaceOps
{
    private short _next = 5;

    public short FailAfter { get; set; } = short.MaxValue;

    public int Made { get; private set; }

    public short CreateSubSurface(int parent, int left, int top, int right, int bottom)
    {
        log.Add($"sub {parent} {left},{top},{right},{bottom}");
        return Next();
    }

    public short CreateSurface(int left, int top, int right, int bottom)
    {
        log.Add($"make {left},{top},{right},{bottom}");
        return Next();
    }

    public void DeleteSurface(int handle) => log.Add($"delete {handle}");

    public void CopyPixels(int source, int destination) => log.Add($"copy {source}>{destination}");

    private short Next() => ++Made > FailAfter ? (short)-1 : _next++;
}

/// <summary>The services the widget routines are given, over one shared log.</summary>
internal sealed class DrawRig
{
    public DrawRig()
    {
        Recorder = new WidgetRecorder();
        Log = Recorder.Calls;
        Context = new FakeDrawContext(Log);
        Cursor = new LoggingCursor(Log);
        Colors = WidgetRecorder.Colors();
        Services = new GuiDrawServices(Context, Cursor, Colors, Recorder, Recorder);
    }

    public WidgetRecorder Recorder { get; }

    public List<string> Log { get; }

    public FakeDrawContext Context { get; }

    public LoggingCursor Cursor { get; }

    public GuiColors Colors { get; }

    public GuiDrawServices Services { get; }
}
