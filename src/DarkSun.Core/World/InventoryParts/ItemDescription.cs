using DarkSun.Core.Frontend;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.World.Inventory;

/// <summary>The window that describes a scripted item: a picture and a text picked by the item's counter.</summary>
// orig: overlay 200 sub_936D6 exe 0x8C5F6 (matched); tests: ItemDetailsPanelTests
public sealed class ItemDescription(GameWorld world, IItemDetailsHost host)
{
    private const int WindowX = 0x56;
    private const int WindowY = 0x38;
    private const int TextControl = 0x3C28;
    private const int ArtControl = ScreenIds.ArtControl;
    private const int ArtMask = 0x60;
    private const int Indent = 5;
    private const int BufferSize = 0xC8;
    private const int DescriptionMode = 6;
    private const int DefaultMode = 4;
    private const int Unknown = 0x34A6;
    private const int FarCounterText = 0x3E8;
    private const int LowIcons = 0x8A;
    private const int MiddleIcons = 0xAC;
    private const int HighIcons = 0xF9;
    private const int TextIcons = 0xC4;

    /// <summary>The world whose texts are read.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    private readonly IItemDetailsHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>The window that was opened last (the pointer DS:40DF).</summary>
    public IWindowCanvas? Window { get; private set; }

    /// <summary>
    /// The icon and the text id a counter stands for: counters 1..0x8A show icons from 0x5208, up to 0xAC from 0xBB8, from 0xF8 on from 0xC1C; the counters
    /// between show the icon 0x2B5F, those from 0xC4 up (not 0) with their own icon from 0xBE4 and the text 1000.
    /// </summary>
    /// <param name="counter">the item's counter (its count or charge byte)</param>
    /// <returns>the ICON resource id, and the NIPS resource id of the text</returns>
    // orig: sub_936D6 exe 0x8C5F6: the counter less one as an unsigned word: below 0x8A + 0x5208; below 0xAC + 0xBB8 - 0x8A; plus one at 0xF9 or more
    // (a 16-bit wrap sends 0) + 0xC1C - 0xF9 + 1; else from 0xC4 up with a counter other than 0: + 0xBE4 - 0xC4 and the text id 0x3E8; else 0x2B5F
    public static (int Icon, int Text) Pick(int counter)
    {
        var index = (ushort)(counter - 1);
        if (index < LowIcons)
        {
            return (index + 0x5208, counter);
        }
        if (index < MiddleIcons)
        {
            return (index + 0xBB8 - LowIcons, counter);
        }
        if ((ushort)(index + 1) >= HighIcons)
        {
            return (index + 0xC1C - HighIcons + 1, counter);
        }
        return !(index < TextIcons || counter == 0) ? (index + 0xBE4 - TextIcons, FarCounterText) : (ItemDetailsPanel.DefaultIcon, counter);
    }

    /// <summary>Opens the description window for an item's counter and fills it.</summary>
    /// <param name="counter">the item's counter</param>
    // orig: sub_936D6 exe 0x8C5F6: the display hold, sub_29D26(6), the window 0x3C8F (sub_6BCD2, position dword 0x380056, DS:40DF), the ICON (when its id is
    // not 0) drawn at (+9, +8) and freed; a 200-byte buffer whose bytes 0..4 become spaces and from byte 5 the NIPS text of the text id, or the text DS:34A6
    // ("     UNKNOWN") when the read fails; sub_3D896(window, 0x3C28, buffer); sub_6BD48(window, 0x3B60, callback, 0x60); sub_284FD(1); sub_6C103(0x11771);
    // sub_284BD(1); sub_29D26(4)
    // DIVERGENCE: sub_284FD(1) and sub_284BD(1) are the display's; the prompt and cursor go to the item use presentation
    public void Show(int counter)
    {
        _host.SetMode(DescriptionMode);
        var window = _host.OpenDescriptionWindow(WindowX, WindowY);
        Window = window;
        var (icon, textId) = Pick(counter);
        if (icon != 0 && _host.Icon(icon) is { } picture)
        {
            picture.Draw(window.Left + 9, window.Top + 8, 0);
        }
        var text = _host.Description(textId);
        var line = text is null ? World.InterfaceData!.Text(Unknown) : new string(' ', Indent) + Trim(text);
        window.SetTextBox(TextControl, line);
        _host.SetControlCallback(window, ArtControl, ArtMask);
        window.Refresh();
        World.ItemUse.Presentation.SetPrompt(GuiCursorResource.Default, 1);
        window.SetMode(DefaultMode);
    }

    // the buffer holds the indent, the text and a terminator in 200 bytes
    private static string Trim(string text) => text.Length > BufferSize - Indent - 1 ? text[..(BufferSize - Indent - 1)] : text;
}
