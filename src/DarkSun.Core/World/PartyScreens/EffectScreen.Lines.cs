using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>What the effect screen knows of one effect kind: the name the help line shows and the ICON chunk its list button draws (0 for a kind it does not list).</summary>
// orig: a record of six bytes of the table at 3F8D:FFFA + 6 * kind: a far pointer to the name text (four bytes) and the ICON chunk id (a word)
public readonly record struct EffectKindEntry(string? Name, int Icon);

// The effect screen's list of buttons (overlay 187): building the list of effects and prepared powers and drawing its buttons, and the buttons' pointer callback.
public sealed partial class EffectScreen
{
    /// <summary>The control of the first list button (0x2BCD); the buttons follow.</summary>
    public const int FirstControl = ScreenWindow.FirstListControl;

    /// <summary>The frame of the frame set drawn behind each button's icon, over a button the pointer enters and over a button the pointer leaves or presses.</summary>
    public const int ButtonFrame = 2;
    public const int EnterFrame = 8;
    public const int LeaveFrame = 5;

    /// <summary>The pointer actions the buttons' callback takes: enter, leave and press.</summary>
    public const int ActionEnter = GuiPointerAction.Enter;
    public const int ActionLeave = GuiPointerAction.Leave;
    public const int ActionPress = GuiPointerAction.Release;

    // the ICON chunk of the first psionic power, and the powers the prepared-power part of the list may show (0x18 to 0x21 but five)
    private const int FirstPowerIcon = QuickSpellPanel.FirstPsionicIcon;

    // the text of the help line when the pointer leaves a button: the empty text at DS:1FF0
    private const int LeaveText = 0x1FF0;

    // the most buttons the list draws
    private const int Buttons = 0x23;

    // the room of the collected kinds: two scans of at most 0x4A kinds each
    private const int KindRoom = 2 * EffectListOperations.MaxKinds;

    /// <summary>The effect screen's window, or null while there is none.</summary>
    // orig: the active window DS:11A4 while the screen is up
    public IWindowCanvas? Window { get; set; }

    /// <summary>The number of leading effect entries that the player cannot end (the kinds whose bit in the kind table is clear).</summary>
    // orig: DS:93FF
    // UNCERTAIN: the meaning is read from the press callback, which ends only the entries from this one on; the kind table's two classes are not named
    public short LockedCount { get; set; }

    /// <summary>The number of prepared powers the list shows, counted by the draw (also those whose icon cannot be read).</summary>
    // orig: DS:93FD
    public short PreparedCount { get; set; }

    /// <summary>The classification of the effect kinds the list is built by (<see cref="EffectKindFlags.FromExecutable"/>); the world's table loader sets it.</summary>
    public EffectKindFlags? KindFlags { get; set; }

    /// <summary>The name and icon of each effect kind: the entry of kind k is at index k - 1.</summary>
    // orig: the records of 3F8D:FFFA + 6 * kind
    // the table is initial data of the executable (EffectKindTable.FromExecutable, set by GameWorld.LoadExecutableTables); a kind outside the table has no name and no icon
    public EffectKindEntry[] Kinds { get; set; } = [];

    private IPartyPresentation Presentation => World.PartyPresentation;

    private IWindowCanvas EffectWindow => Window ?? throw new InvalidOperationException("The effect screen's window is not open (DS:11A4 is null).");

    /// <summary>The name and icon of an effect kind (a signed byte); a kind the table does not have gives no name and icon 0.</summary>
    public EffectKindEntry KindEntry(int kind) => (uint)(kind - 1) < (uint)Kinds.Length ? Kinds[kind - 1] : default;

    /// <summary>
    /// Builds the list of the member's effects and draws it: the kinds of the effects the member holds, those with the clear bit first, are listed (the kinds with no
    /// icon are dropped), each in a button with its icon; the member's prepared powers follow, each in a button of its own.
    /// </summary>
    // orig: sub_86C1A exe 0x7EDFA (mechanical asm): sub_7F094 (ActorConditions.Of) fills the member's condition mask; sub_5291A (the stub of sub_7F280,
    // EffectListOperations.CollectKinds) lists the kinds with the clear bit of the kind table (filter 0) into DS:93FF's count, then those with the set bit (filter 1)
    // after them; the total DS:9401 and DS:93FF are held to 0x23; the kinds go into the first bytes of the three-byte entries of DS:9396. Then for each entry
    // while the button is below 0x23: a kind whose table record has icon 0 is cut out of the list (the later entries move up, the total drops) and the entry is
    // tried again; otherwise its ICON is read and, when it is there, the button's rectangle (sub_3B0F1) gives the corner, the frame set's frame 2 and the icon (one
    // pixel in) are drawn there (sub_78AC0, each with a flush). DS:93FD is cleared; then for each power 0x18 to 0x21 while the button is below 0x23, except 0x19, 0x1A,
    // 0x1D, 0x1F and 0x20, whose bit 1 is set in 37F0:0077 + 0x22 * member + power: DS:93FD counts it, its ICON 0xBB8 + the power is read and drawn on the next button the
    // same way, and the button number goes up only when the icon was there
    // C: the kind compares and copies are bytes; the counts are words held with signed compares
    // DIVERGENCE: a world without an effect list has no conditions; a world whose kind table is not loaded lists no effects (each kind has icon 0)
    public void Draw()
    {
        var window = EffectWindow;
        var table = World.Effects?.Table;
        var flags = KindFlags ?? throw new InvalidOperationException("The effect kind table is not set (EffectScreen.KindFlags).");
        Span<byte> kinds = stackalloc byte[KindRoom];
        var locked = 0;
        var total = 0;
        if (table is not null)
        {
            var conditions = ActorConditions.Of(table, Member);
            locked = EffectListOperations.CollectKinds(table, flags, Member, 0, conditions.Bytes, kinds);
            total = locked + EffectListOperations.CollectKinds(table, flags, Member, 1, conditions.Bytes, kinds[locked..]);
        }
        EffectCount = (short)Math.Min(total, Buttons);
        LockedCount = (short)Math.Min(locked, Buttons);
        for (var i = 0; i < EffectCount; i++)
        {
            List[i * EntrySize] = kinds[i];
        }
        var button = 0;
        var rectangle = default(GuiRectangle);
        while (button < Buttons && button < EffectCount)
        {
            var entry = KindEntry((sbyte)List[button * EntrySize]);
            if (entry.Icon == 0)
            {
                for (var i = button; i < EffectCount; i++)
                {
                    // C: the entry after the last of a full list is the byte after the list, DS:93FF, the low byte of the locked count
                    var next = (i + 1) * EntrySize;
                    List[i * EntrySize] = next < List.Length ? List[next] : (byte)LockedCount;
                }
                EffectCount--;
                continue;
            }
            DrawButton(window, button, Presentation.LoadIcon((ushort)entry.Icon), ref rectangle);
            button++;
        }
        PreparedCount = 0;
        for (var power = FirstListedPower; button < Buttons && power < PowerEnd; power++)
        {
            if (UnlistedPowers.Contains(power) || (World.Psionics.Flags(Member, power) >> 1 & 1) == 0)
            {
                continue;
            }
            PreparedCount++;
            if (Presentation.LoadIcon(power + FirstPowerIcon) is { } icon)
            {
                DrawButton(window, button, icon, ref rectangle);
                button++;
            }
        }
    }

    // draws a button: the frame set's frame behind it and the icon one pixel inside (each flushed); a button whose icon is missing is left alone
    private void DrawButton(IWindowCanvas window, int button, IPieceBitmap? icon, ref GuiRectangle rectangle)
    {
        if (icon is null)
        {
            return;
        }
        ScreenWindow.QueryRectangle(window.Controls, FirstControl + button, ref rectangle);
        var x = unchecked((short)(rectangle.Left + window.Left));
        var y = unchecked((short)(rectangle.Top + window.Top));
        Presentation.DrawBitmap(World.ScreenWindow.Frames, x, y, ButtonFrame, present: true);
        Presentation.DrawBitmap(icon, x + 1, y + 1, 0, present: true);
    }

    /// <summary>
    /// The callback of the list buttons. The pointer entering a button frames it and writes the name of its effect or prepared power on the help line; leaving frames
    /// it the other way and clears the line; pressing it ends the effect or clears the prepared power (an effect of the first, locked entries only frames it) and
    /// draws the window again.
    /// </summary>
    /// <param name="message">The message: the control in word 1 and the pointer action in word 2.</param>
    /// <returns>0.</returns>
    // orig: sub_86AB7 exe 0x7EC97 (mechanical asm; the control at [bp+8], the action at [bp+0xA]): the button index is the control less the first list control and its rectangle is read
    // (sub_3B0F1); with DS:9401 + DS:93FD entries, an index outside them does nothing. Enter (2): sub_78AC0 draws the frame set's frame 8 at the button, then sub_7914D
    // (HudText.DrawDescription) writes the line 0x2C06 with the name of the kind of the entry (the record 3F8D:FFFA + 6 * kind) for an effect entry (index below DS:9401)
    // or sub_677CC (SpellMemory.PowerName) of the power sub_86F62 gives (PreparedPower) for a prepared power. Leave (4): frame 5 and the empty text DS:1FF0. Press (0x20):
    // frame 5, and when the index is not below DS:93FF: sub_86FBD (Dismiss) with mode 0 for an effect entry or 1 for a prepared power; then sub_364D8 (the redraw)
    // C: the indices compare as signed words; the kind is a signed byte and its record is six bytes on
    // DIVERGENCE: a kind the table does not have gives a name of nothing (the original reads the bytes around the table); the draws need the host's window
    public int ButtonCallback(ReadOnlySpan<short> message)
    {
        var window = EffectWindow;
        var control = (ushort)message[1];
        var index = unchecked((short)(control - FirstControl));
        window.Controls.GetRectangle(control, out var rectangle);
        var x = unchecked((short)(rectangle.Left + window.Left));
        var y = unchecked((short)(rectangle.Top + window.Top));
        var shown = unchecked((short)(EffectCount + PreparedCount));
        if (shown <= 0 || shown <= index)
        {
            return 0;
        }
        switch ((ushort)message[2])
        {
            case ActionEnter:
                Presentation.DrawBitmap(World.ScreenWindow.Frames, x, y, EnterFrame, present: true);
                Describe(window, index < EffectCount ? KindEntry(Kind(index)).Name ?? string.Empty
                    : (PowerNameAnswer ?? World.Spells.PowerName)((PreparedPowerAnswer ?? PreparedPower)(index)) ?? string.Empty);
                break;
            case ActionLeave:
                Presentation.DrawBitmap(World.ScreenWindow.Frames, x, y, LeaveFrame, present: true);
                Describe(window, World.InterfaceData?.Text(LeaveText) ?? string.Empty);
                break;
            case ActionPress:
                Presentation.DrawBitmap(World.ScreenWindow.Frames, x, y, LeaveFrame, present: true);
                if (index >= LockedCount)
                {
                    (DismissAnswer ?? Dismiss)(index < EffectCount ? EndEffect : EndPreparedPower, index);
                }
                window.Redraw();
                break;
        }
        return 0;
    }

    // the routines ButtonCallback calls, answered at the boundary by the generated-input differential (contracts/differential/callbacks-v1); null: the screen's
    // and the world's own (PreparedPower, SpellMemory.PowerName, Dismiss, HudText.DrawDescription)
    internal Func<int, int>? PreparedPowerAnswer { get; set; }

    internal Func<int, string?>? PowerNameAnswer { get; set; }

    internal Action<byte, int>? DismissAnswer { get; set; }

    internal Action<IWindowCanvas, int, string>? DescriptionAnswer { get; set; }

    private void Describe(IWindowCanvas window, string text) => (DescriptionAnswer ?? World.HudText.DrawDescription)(window, HudText.DescriptionControl, text);
}
