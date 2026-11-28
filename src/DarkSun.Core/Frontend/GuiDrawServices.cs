namespace DarkSun.Core.Frontend;

/// <summary>
/// What the widget draw routines work through: the drawing context (clip list and origin), the software cursor they hide around their drawing, the GUI colours, and the
/// shape and text drawing of the host. The original reaches all of them through globals and the graphics layer.
/// </summary>
/// <param name="Context">the clip list and origin</param>
/// <param name="Cursor">the software cursor</param>
/// <param name="Colors">the ten GUI palette indices</param>
/// <param name="Shapes">lines, rectangles, points and bitmaps</param>
/// <param name="Text">the text drawing</param>
// orig: DS:A37C and the clip cells (IGuiDrawContext), the cursor routines sub_3964D / sub_3988F / sub_39628 / sub_3986A, the colour words DS:A1BF.. (GuiColors), the primitives sub_3E9B4 .. (IGuiWidgetPainter)
// and the text routine sub_3F0C4 (IGuiTextPainter)
public sealed record GuiDrawServices(IGuiDrawContext Context, IGuiCursor Cursor, GuiColors Colors, IGuiWidgetPainter Shapes, IGuiTextPainter Text);
