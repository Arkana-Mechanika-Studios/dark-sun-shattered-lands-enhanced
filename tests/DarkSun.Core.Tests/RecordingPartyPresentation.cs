using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>A party presentation that logs every call, for the party screens' tests; it knows the icons and bitmaps a test registers.</summary>
internal sealed class RecordingPartyPresentation : IPartyPresentation
{
    /// <summary>
    /// The calls, in order, as text: "bitmap n x y mode", "frame x y f", "icon id x y", "draw bitmap x y f shown or quiet", "close", "load icon id", "load bitmap id",
    /// "clipped bitmap x y l t r b" and "close class".
    /// </summary>
    public List<string> Calls { get; } = [];

    /// <summary>The ICON chunks the host can read, by id.</summary>
    public Dictionary<int, IPieceBitmap> Icons { get; } = [];

    /// <summary>The BMP chunks the host can read, by id.</summary>
    public Dictionary<int, IPieceBitmap> Bitmaps { get; } = [];

    /// <summary>Whether a clipped draw can make its sub-surface.</summary>
    public bool ClipSucceeds { get; set; } = true;

    public void DrawInterfaceBitmap(int number, int x, int y, int mode) => Calls.Add($"bitmap {number} {x} {y} {mode}");

    public void DrawSlotFrame(int x, int y, int frame) => Calls.Add($"frame {x} {y} {frame}");

    public void DrawIcon(int icon, int x, int y) => Calls.Add($"icon {icon:X} {x} {y}");

    public void DrawBitmap(object? bitmap, int x, int y, int frame, bool present) => Calls.Add($"draw {bitmap} {x} {y} {frame} {(present ? "shown" : "quiet")}");

    public void CloseCommandBar() => Calls.Add("close");

    public IPieceBitmap? LoadIcon(int icon)
    {
        Calls.Add($"load icon {icon:X}");
        return Icons.GetValueOrDefault(icon);
    }

    public IPieceBitmap? LoadBitmap(int id)
    {
        Calls.Add($"load bitmap {id:X}");
        return Bitmaps.GetValueOrDefault(id);
    }

    public bool DrawBitmapClipped(IPieceBitmap bitmap, int x, int y, int clipLeft, int clipTop, int clipRight, int clipBottom)
    {
        Calls.Add($"clipped {bitmap} {x} {y} {clipLeft} {clipTop} {clipRight} {clipBottom}");
        return ClipSucceeds;
    }

    public void CloseClassWindow() => Calls.Add("close class");

    public void ClosePickerWindow() => Calls.Add("close picker");

    public void CloseSpellWindow() => Calls.Add("close spell");

    public void CloseEffectWindow() => Calls.Add("close effect");

    public void Delay(int ticks) => Calls.Add($"delay {ticks}");

    public void DrawTextWindowPortrait() => Calls.Add("portrait");
}

/// <summary>A bitmap with a name, a size and a log of where it is drawn on the screen.</summary>
internal sealed class NamedBitmap(string name, int width, int height, List<string> log) : IPieceBitmap
{
    public int Width(int frame) => width;

    public int Height(int frame) => height;

    public void Draw(int x, int y, int frame) => log.Add($"put {name} {x} {y} {frame}");

    public override string ToString() => name;
}
