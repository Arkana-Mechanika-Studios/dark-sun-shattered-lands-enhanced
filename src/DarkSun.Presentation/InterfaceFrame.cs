namespace DarkSun.Presentation;

/// <summary>The picture of the interface frame, a bitmap of several frames drawn at (10, 10) on a screen page.</summary>
/// <param name="canvases">the pixels behind the surface handles</param>
/// <param name="art">RESOURCE.GFF's pictures</param>
// orig: sub_2956E exe 0x1E96E (matched); tests: InterfaceFrameTests
public sealed class InterfaceFrame(SurfaceCanvases canvases, GuiArt art)
{
    /// <summary>The BMP resource of the frame picture.</summary>
    // orig: vm_resource_read(BMP 0x1394) in sub_6C31A exe 0x627CA (replaced by GuiArt.Image's on-demand load)
    public const int BitmapId = 0x1394;

    private const short Left = 0xA;
    private const short Top = 0xA;

    /// <summary>The frame of the picture last drawn (a word at 38CD:0000), which the panel redraw (sub_299CD) draws again.</summary>
    // orig: word state_38CD_0000 (mechanic_item 470bba)
    public ushort Frame { get; private set; }

    /// <summary>
    /// Draws a frame of the picture at (10, 10) on a surface and remembers the frame; with <paramref name="both"/> set and the surface one of the two screen pages, the other page gets
    /// the same picture. A negative frame, or a game with no such picture, draws nothing and keeps the frame.
    /// </summary>
    /// <param name="surface">the surface drawn on</param>
    /// <param name="frame">the frame of the picture</param>
    /// <param name="both">1 to draw on the other page too</param>
    // orig: sub_2956E exe 0x1E96E matched (surface, frame, mode): a negative frame returns; the picture DS:E95645 is loaded when null (sub_6C31A) and a null one returns; DS:470BBA = frame;
    // gfx_draw_bitmap_checked (surface, 10, 10, flags 0, picture, frame); only for mode 1, and the surface 0 or 1, the same on 1 - surface
    // UNVERIFIED: no original case; ported from the matched C
    public void Draw(short surface, short frame, short both)
    {
        if (frame < 0)
        {
            return;
        }
        if (art.Image("BMP ", BitmapId, frame) is not { } image)
        {
            return;
        }
        Frame = (ushort)frame;
        canvases.DrawChecked(surface, Left, Top, image);
        if (both != 1 || surface is not (0 or 1))
        {
            return;
        }
        canvases.DrawChecked((short)(1 - surface), Left, Top, image);
    }
}
