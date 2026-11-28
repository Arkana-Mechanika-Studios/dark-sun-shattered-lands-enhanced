namespace DarkSun.Core.World.Regions;

/// <summary>
/// What the region transition needs of the host that the world does not model: the scene's display (the picture of the new region, the
/// palette, the music, the message windows). The world's part of every step is done in the world; these members only tell the host what
/// the original's display routines did at that point. Each member names the original routines it stands for.
/// </summary>
// UNCERTAIN: the display routines are named from sub_27F55's and sub_729F7's call sequences; their effect on the video state is the host's
public interface IRegionHost
{
    /// <summary>The scene closes for a region change: the picture's buffers and the cursor bitmaps are given up.</summary>
    // orig: sub_27F55 exe 0x1D355 with the suspend flag: sub_3FB3C(DS:RMAP buffer), sub_348B2(region file), sub_6BD48 / sub_3575A / sub_79C49
    // (the interface windows), sub_6C365 (cursor bitmaps) and sub_6C5C1(region) (the region's RDAT)
    void SuspendScene(int region);

    /// <summary>The scene is built again for the region now current: the region file, its palette and map picture, the bitmaps of its objects, the windows.</summary>
    // orig: sub_27F55 exe 0x1D355 rebuild: sub_6BDE8 (RGNxx.GFF), sub_31ADB (PAL / RMAP), sub_2F243 (the region's BMP chunks), sub_6C31A,
    // sub_315E0 (the bitmaps of the visible objects), sub_6BD48 / sub_3575A / sub_79C49
    void RebuildScene(int region, bool fresh);

    /// <summary>The "please wait" window that stands over the scene while the regions change.</summary>
    // orig: sub_60B17 (BusyLine: a window with the string at DS:14B3, drawn, presented and closed at once)
    void Waiting();

    /// <summary>A guest leaves the party with the selected member: the guest's things go to a party member and a message tells it.</summary>
    // orig: sub_7C5F0 exe 0x73B30 (4281:006B), called first by sub_729F7 when a guest is present (sub_7BEE0)
    // DIVERGENCE: the hand-over is the host's; the world does nothing for it
    void GuestLeaves(int selected);

    /// <summary>An error message (the original ends the program with it or shows it in a window).</summary>
    // orig: sub_520A4 (fatal) and sub_6B0CC (window)
    void Message(string text);
}

/// <summary>A host with no screen.</summary>
// DIVERGENCE: the world starts with this host; the SDL host replaces it
public sealed class NullRegionHost : IRegionHost
{
    public static NullRegionHost Instance { get; } = new();

    public void SuspendScene(int region)
    {
    }

    public void RebuildScene(int region, bool fresh)
    {
    }

    public void Waiting()
    {
    }

    public void GuestLeaves(int selected)
    {
    }

    public void Message(string text)
    {
    }
}
