using DarkSun.Core.Frontend;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The window in which a member picks spells to learn (overlay 196): the list of the spells of one level the member does not hold, with an icon button for
/// each. It shares the picker window (40B0:0000) and the frame set with <see cref="PowerPicker"/>.
/// </summary>
// orig: overlay 196: sub_8CDC9 exe 0x85619 (matched C); the window is 40B0:0000 (PowerPicker.Window), the member 3931:025B (InventoryState.SelectedActor), the spell
// level DS:4AEC (HudText.LevelOrPicks) and the list 3931:0007; the picker's opener sub_8CD10 is in SpellPicker.Open.cs (its window events and its button events are in SpellPicker.Events.cs, the closer is
// PowerPicker.Close); tests: SpellPickerTests, PickerEventsTests
public sealed partial class SpellPicker(GameWorld world)
{
    /// <summary>The control of the first list button (0x2BCD); the buttons follow, 0x15 of them.</summary>
    public const int FirstControl = PowerPicker.FirstControl;

    /// <summary>The list buttons the picker's window has (the controls 0x2BCD to 0x2BE1).</summary>
    public const int Buttons = PowerPicker.Buttons;

    /// <summary>The ICON chunk of the first spell.</summary>
    public const int FirstSpellIcon = ScreenIds.SpellIconBase;

    /// <summary>The callback a list button takes: sub_8D0D0 (exe 0x85920), the picker's button action handler.</summary>
    public const uint ButtonCallback = 0x85920;

    /// <summary>The frame of the frame set that is drawn over each button.</summary>
    public const int ButtonFrame = 0;

    // the kinds mask the list asks for, and the pointer actions the callback takes (enter, leave, press, right press)
    private const int SpellKinds = 1;
    private const int ButtonMask = 0x66;

    // the room of the list: the most spells the list function can store (0xAB without a level)
    private const int ListCapacity = 0xAB;

    /// <summary>The world whose member picks.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The spells the picker lists: spell numbers, the first <c>count</c> of them valid.</summary>
    // orig: the words from 3931:0007
    // DIVERGENCE: the original's list is the 20 words before the frame set pointer (3931:0007 to 3931:002F), enough for a level; the list here also holds the
    // 0xAB spells of a list without a level, which the original would run over the pointer with
    public short[] Spells { get; } = new short[ListCapacity];

    private IPartyPresentation Presentation => World.PartyPresentation;

    /// <summary>
    /// Builds the list of spells the member may pick and draws it: the spells of the level that the member does not hold each get a button with the picker's
    /// callback, the spell's icon one pixel inside the button and the frame set's plain frame over it; the buttons past the list lose their callbacks.
    /// </summary>
    /// <returns>0.</returns>
    // orig: sub_8CDC9 exe 0x85619 (matched C): sub_67D61 (SpellLists.Learnable) lists the spells of the member 3931:025B of kind 1 and of the level DS:4AEC into
    // the list; for the nth spell: sub_6BD48 (GuiControls.SetControlData) gives the control 0x2BCD + n the callback sub_8D0D0 and the mask 0x66; the ICON
    // 0x5208 + spell is read, and when it is there the control's rectangle (sub_3B0F1) gives the corner, the icon is drawn at the window's origin + the corner +
    // (1, 1) (gfx_draw_bitmap_checked, no flush); with the frame set loaded, its frame 0 is drawn at the window's origin + the corner (sub_78AC0). Then every
    // control from 0x2BCD + n to 0x2BE1 gets the callback 0 and the mask 0
    // C: the rectangle is a local: an icon that cannot be read leaves the last one's, and the first has none (the original reads the stack there; zeros here); the
    // level is a signed byte, so 0xFF lists the spells of every level
    // DIVERGENCE: the window is the picker's (PowerPicker.Window); without one the function raises, where the original would read through a null pointer
    public int BuildList()
    {
        var window = World.PowerPicker.Window ?? throw new InvalidOperationException("The picker's window is not open (40B0:0000 is null).");
        var count = World.SpellLists.Learnable(World.Inventory.State.SelectedActor, Spells, SpellKinds, World.HudText.LevelOrPicks);
        var rectangle = default(GuiRectangle);
        for (var index = 0; index < count; index++)
        {
            var control = FirstControl + index;
            GuiControls.SetControlData(window.Controls, control, ButtonCallback, ButtonMask);
            if (Presentation.LoadIcon(Spells[index] + FirstSpellIcon) is { } icon)
            {
                ScreenWindow.QueryRectangle(window.Controls, control, ref rectangle);
                Presentation.DrawBitmap(icon, unchecked((short)(rectangle.Left + window.Left + 1)), unchecked((short)(rectangle.Top + window.Top + 1)), 0, present: false);
            }
            if (World.ScreenWindow.Frames is { } frames)
            {
                Presentation.DrawBitmap(frames, unchecked((short)(rectangle.Left + window.Left)), unchecked((short)(rectangle.Top + window.Top)), ButtonFrame, present: true);
            }
        }
        for (var index = count; index < Buttons; index++)
        {
            GuiControls.SetControlData(window.Controls, FirstControl + index, 0, 0);
        }
        return 0;
    }
}
