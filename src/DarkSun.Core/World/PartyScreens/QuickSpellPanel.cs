using DarkSun.Core.Frontend;
using DarkSun.Core.World.Powers;
using DarkSun.Core.World.Resting;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The quick-spell panel of a party member (window 0x36B2): six slots, each showing the icon of a spell or psionic power the member used lately, dimmed when
/// the power cannot be used now. This type holds the panel's state and its redraw; the window's opener and callbacks are not part of it yet.
/// </summary>
// orig: overlay 154: sub_6088F exe 0x55F4F (mechanical asm, the window's draw hook); the state is DS:4AFB (the member), the member's history words at DS:4AFD
// (six words each, 30 bytes apart: the entry is a spell or psionic index + 1, 0 for none), the window (37BB:000E) and the frame set 3931:002F; tests:
// QuickSpellPanelTests
public sealed partial class QuickSpellPanel(GameWorld world)
{
    /// <summary>The slots of the panel.</summary>
    public const int Slots = 6;

    /// <summary>The control of the first slot (0x2BCD); the slot controls follow.</summary>
    public const int FirstControl = ScreenIds.FirstListControl;

    /// <summary>The entries below this are spells of the first kind (arcane), from it priest spells; from <see cref="FirstPsionic"/> psionic powers.</summary>
    public const int FirstPriest = 0x45;

    /// <summary>The first psionic entry; the entries from <see cref="PowerCount"/> on name no power.</summary>
    public const int FirstPsionic = 0x8A;

    /// <summary>The number of entries that name a power.</summary>
    public const int PowerCount = 0xAC;

    /// <summary>The ICON chunk of the first spell (0x5208), of the first psionic power (0xBB8) and of an empty or unknown entry (0x2B5F).</summary>
    public const int FirstSpellIcon = ScreenIds.SpellIconBase;
    public const int FirstPsionicIcon = 0xBB8;
    public const int UnknownIcon = ScreenIds.UnknownIcon;

    /// <summary>The frames of the frame set the panel draws: the slot's own and the dimming.</summary>
    public const int SlotFrame = 2;
    public const int DimFrame = 6;

    // the counters of the spells the member has left to cast (DS:4B08 for the first kind, DS:4B11 for the second), 30 bytes per member
    internal const int FirstKindCounters = 0x4B08;
    internal const int SecondKindCounters = 0x4B11;

    /// <summary>The world whose party the panel shows.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The member whose panel is shown.</summary>
    // orig: DS:4AFB
    public int Member { get; set; }

    /// <summary>The controls of the panel's window, or null while there is none.</summary>
    // orig: the window 37BB:000E
    // DIVERGENCE: without a window the slot controls have no rectangle (the original always has the window while its redraw runs); each slot is then drawn at the
    // window's corner
    public GuiControls? Controls { get; set; }

    /// <summary>The window's corner on the screen (the words at +150 and +152 of the window record).</summary>
    public int WindowLeft { get; set; }

    /// <summary>See <see cref="WindowLeft"/>.</summary>
    public int WindowTop { get; set; }

    /// <summary>Whether the panel's frame set is loaded (the far pointer 3931:002F is not null); without it no frame is drawn.</summary>
    // orig: 3931:002F, loaded with sub_7BD24(8)
    public bool FramesLoaded { get; set; }

    private IPartyPresentation Presentation => World.PartyPresentation;

    /// <summary>The history entry of a slot of a member: a spell or psionic index + 1, 0 for none.</summary>
    // orig: the word at DS:4AFD + 30 * member + 2 * slot (the cells ItemUse.RecordHistory keeps)
    public int History(int member, int slot)
    {
        var at = SpellMemory.CounterAt + member * RestCache.Stride + 2 * slot;
        return World.ItemUse.MemoryByte(at) | World.ItemUse.MemoryByte(at + 1) << 8;
    }

    /// <summary>
    /// Draws the six slots: each gets the slot frame, then the icon of its entry one pixel inside it, then the dimming frame when the power cannot be used now.
    /// </summary>
    /// <returns>0.</returns>
    // orig: sub_6088F exe 0x55F4F (mechanical asm, checked against it): for each of the six slot controls (0x2BCD + slot) the control's rectangle (sub_3B0F1) gives
    // the corner, relative to the window; with the frame set loaded frame 2 is drawn there; the entry is the member's history word, an empty one ends the slot;
    // the entry less one is a spell below 0x8A (below 0x45 of the first kind, counters at DS:4B08, else the second, DS:4B11) whose icon is 0x5208 + the entry,
    // a psionic power below 0xAC (icon 0xBB8 + the power) or nothing (icon 0x2B5F); the icon is drawn at the corner + (1, 1); with the frame set loaded and the
    // power not usable, frame 6 is drawn over the slot
    // a spell is usable when its counter (DS:4B08 or 4B11 + 30 * member + the group byte of 3FB9:019C + 7 * spell) is not zero, the member is not out of play
    // (sub_9106D, SpellScreenRules.IsOutOfPlay) and the member has not acted this round in combat (37BD:00AF + member zero, or the mode word 377E:0019 zero); a
    // psionic power when sub_66AE0 (PsionicPermission.CanStart) allows it and the same acted test holds
    // C: the "usable" word is initialised once, before the first slot: an entry that names no power (0xAC or more) keeps the answer of the slot before it
    // BUG: the permission for a psionic power is asked for the index 0xB2E + the power, not the power: the original adds the icon offset to the register before it
    // subtracts 0x8A for the call (sub_5FFBC asks for the power itself). The question is asked as the original asks it
    // DIVERGENCE: the original reads the power flags and the cost table far past their ends there (other data of the image); PsionicPermission reads past the
    // table as 0, so the power is not known and is dimmed here
    // C: the entry and the counters are words and bytes; the compare of the entry with 0x8A and 0xAC is unsigned
    public int Redraw()
    {
        var usable = false;
        for (var slot = 0; slot < Slots; slot++)
        {
            var rectangle = default(GuiRectangle);
            Controls?.GetRectangle(FirstControl + slot, out rectangle);
            var x = rectangle.Left + WindowLeft;
            var y = rectangle.Top + WindowTop;
            if (FramesLoaded)
            {
                Presentation.DrawSlotFrame(x, y, SlotFrame);
            }
            var entry = History(Member, slot);
            if (entry == 0)
            {
                continue;
            }
            var power = (ushort)(entry - 1);
            int icon;
            if (power < FirstPsionic)
            {
                usable = SpellUsable(power);
                icon = power + FirstSpellIcon;
            }
            else if (power < PowerCount)
            {
                icon = power + FirstPsionicIcon - FirstPsionic;
                // BUG: the icon is already added when the permission is asked for (see above)
                usable = PsionicUsable(PermissionIndex(power, World.Fixed));
            }
            else
            {
                icon = UnknownIcon;
            }
            Presentation.DrawIcon(icon, x + 1, y + 1);
            if (!usable && FramesLoaded)
            {
                Presentation.DrawSlotFrame(x, y, DimFrame);
            }
        }
        return 0;
    }

    // a spell is usable when the member has a counter left for its group, is in play and may still act
    private bool SpellUsable(int spell)
    {
        var kindAt = spell < FirstPriest ? FirstKindCounters : SecondKindCounters;
        var group = World.CombatAi.Tables.PowerGroup(spell);
        if (World.ItemUse.MemoryByte(kindAt + Member * RestCache.Stride + group) == 0 || (OutOfPlayAnswer ?? World.SpellScreens.IsOutOfPlay)(Member))
        {
            return false;
        }
        return MayAct();
    }

    // C: the original step of Redraw (see its BUG): the index 0xB2E + the power in the Classic mode
    internal static int PermissionIndex(int power, bool fixedMode) =>
        // FIX(sub_6088F-psionic-permission-index): the permission is asked for the psionic power itself (the entry less 0x8A), as the window's Open asks it
        fixedMode ? power - FirstPsionic : (ushort)(power + FirstPsionicIcon - FirstPsionic - FirstPsionic);

    private bool PsionicUsable(int power) => (CanStartAnswer ?? World.Psionics.CanStart)(Member, power) && MayAct();

    // the out-of-play test and the psionic permission the redraw asks, answered at the boundary by the generated-input differential
    // (contracts/differential/callbacks-v1); null: SpellScreenRules.IsOutOfPlay and PsionicPermission.CanStart
    internal Func<int, bool>? OutOfPlayAnswer { get; set; }

    internal Func<int, int, bool>? CanStartAnswer { get; set; }

    // the tail the three tests share: the member has not acted this round (37BD:00AF + member), or the world is not in combat (377E:0019)
    private bool MayAct() => World.CombatState.Acted[Member] == 0 || World.Registers.Mode == 0;
}
