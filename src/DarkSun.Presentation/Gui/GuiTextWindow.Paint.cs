using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.Text;

namespace DarkSun.Presentation.Gui;

// The script text window, part: the paint hooks, the portrait and the button states.
public sealed partial class GuiTextWindow
{
    // ---------------------------------------------------------------- the paint hooks

    // orig: sub_84CD0 exe 0x7CC30: the interface picture 0xF at the window's origin, before the controls
    private int PanelPaint(GuiOpenWindow window)
    {
        _panel.Draw(PanelPicture, window.X, window.Y, 0);
        return 0;
    }

    // orig: sub_86010 exe 0x7DF70: the portrait, after the controls
    private int PortraitPaint()
    {
        DrawPortrait(_portrait);
        return 0;
    }

    // orig: sub_85892 exe 0x7D7F2 (the hook, which calls sub_8589E) and sub_8589E exe 0x7D7FE: the menu's title in capitals and the item labels (those past the items empty and disabled), after the controls
    private int MenuPaint()
    {
        if (_menu is not { } menu || _state is not { } state)
        {
            return 0;
        }
        var title = state.Title;
        for (var at = 0; at < title.Length; at++)
        {
            if (title[at] is >= (byte)'a' and <= (byte)'z')
            {
                title[at] -= 32;
            }
        }
        // the colour maps: 0 to 0xFF, the body 0xFE to 0x2F and the shadow 0x14 to 0x11 (%C takes the source and the destination)
        GuiWindowText.Write(menu, MenuTitleX, MenuTitleY, "%C%C%C%s", _stack.Text, 0, 0xFF, 0xFE, 0x2F, 0x14, 0x11, Encoding.Latin1.GetString(title));
        _stack.SetInputMode(InputMode);
        for (var slot = 0; slot < ItemSlots; slot++)
        {
            var id = FirstItem + slot;
            if (slot + state.MenuTop < state.Items.Count)
            {
                var item = state.Items[state.MenuTop + slot];
                menu.SetButtonLabel(id, Encoding.Latin1.GetString(item), _stack.Services.Draw, _stack.Services.Interaction.Target as GuiControlRecord, _stack.Errors);
                ButtonState(menu, id, GuiButtonState.Enable);
            }
            else
            {
                menu.SetButtonLabel(id, string.Empty, _stack.Services.Draw, _stack.Services.Interaction.Target as GuiControlRecord, _stack.Errors);
                ButtonState(menu, id, GuiButtonState.Disable);
            }
        }
        return 0;
    }

    // ---------------------------------------------------------------- the portrait

    /// <summary>The portrait loaded and, with the text window open, drawn at its place in the window.</summary>
    // orig: sub_85F7F exe 0x7DEDF (place and draw) over sub_85EBA exe 0x7DE1A (load: PORT n of GPLDATA.GFF, or BMP 12000 for 0 when a window is open; the number is kept); PortraitPlacement
    private void DrawPortrait(int picture)
    {
        if (_portraitBitmap is null || _portrait != picture)
        {
            // sub_85EBA: the old bitmap is freed; portrait 0 loads the empty frame's picture only when a window is open (else the number becomes 0); the number is kept when a bitmap loaded
            _portraitBitmap = null;
            if (picture == 0)
            {
                if (_text is not null)
                {
                    _portraitBitmap = _art.EmptyPortrait;
                }
                else
                {
                    _portrait = 0;
                }
            }
            else
            {
                _portraitBitmap = _art.Portrait(picture);
            }
            if (_portraitBitmap is not null)
            {
                _portrait = picture;
            }
        }
        if (PortraitPlacement.Where(_text is not null, false) is not (int x, int y) || _portraitBitmap is not { } bitmap)
        {
            return;
        }
        WithoutCursor(() => _stack.Drawing.DrawBitmap(_stack.Cursor.Page, x, y, 0, bitmap, (uint)PortraitPlacement.Frame(picture)));
        _stack.Display.Present();
    }

    // ---------------------------------------------------------------- the buttons

    // sub_3A8EA exe 0x2FCEA: the state of a button, and the button drawn again in the hover mode when the window is shown (its flags 8 or 0x10); a missing button leaves the error message
    private void ButtonState(GuiOpenWindow window, int id, int state)
    {
        if (window.Controls.SetState(id, state) != 0)
        {
            _stack.Errors.ReportMissingButton(id);
            return;
        }
        if ((window.Flags & GuiOpenWindow.ShownFlags) == 0 || window.Controls.Button(id) is not { } button)
        {
            return;
        }
        var draw = _stack.Services.Draw;
        var saved = new SavedDrawContext();
        draw.Context.Save(saved);
        draw.Context.LoadClip(window.Clip);
        draw.Context.SetOrigin(window.X, window.Y);
        window.Controls.DrawButton(button, ButtonDrawMode, _stack.Services.Interaction.Target as GuiControlRecord, draw);
        draw.Context.Restore(saved);
    }
}
