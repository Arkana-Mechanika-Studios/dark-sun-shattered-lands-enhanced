namespace DarkSun.Core.Frontend;

/// <summary>The callback of an AFPM control that is dragged (the dword at +0x70 of its record).</summary>
/// <param name="x">the pointer's x, moved by the control's drag offsets</param>
/// <param name="y">the pointer's y, moved by the control's drag offsets</param>
/// <param name="outX">the x the control is to be moved to (initially the pointer's x)</param>
/// <param name="outY">the y the control is to be moved to (initially the pointer's y)</param>
/// <returns>nonzero to end the mouse handling with -1</returns>
// orig: the far call at +0x70 of the control record in sub_38D14 (GuiManager.HandleMouse): (x, y, far pointer to the x cell, far pointer to the y cell), between the font-selection pair
public delegate int GuiDragCallback(int x, int y, ref int outX, ref int outY);
