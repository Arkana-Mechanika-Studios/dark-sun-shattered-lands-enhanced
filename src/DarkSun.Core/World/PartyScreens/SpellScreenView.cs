using DarkSun.Core.Frontend;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.Resting;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// What the party's spell and psionic screen (overlay 198) draws for the member it shows: the list of spells or powers of the member's group, each in a slot
/// frame with its icon and dimmed when it cannot be used now, and the picture of the member's class group.
/// </summary>
// orig: overlay 198: sub_90C36 exe 0x89716 and sub_90E79 exe 0x89959 (mechanical asm, checked against it); the member is 3931:025B, the window ScreenWindow's, the
// frame set 3931:002F (ScreenWindow.Frames); tests: SpellScreenViewTests
public sealed class SpellScreenView(GameWorld world)
{
    // the most list icons a screen draws (the controls 0x2BCD to 0x2BEE) and the most powers of one group
    private const int IconSlots = 0x23;

    // the ICON chunks of the first spell and of the first psionic power
    private const int FirstSpellIcon = QuickSpellPanel.FirstSpellIcon;
    private const int FirstPsionicIcon = QuickSpellPanel.FirstPsionicIcon;

    // the frames of the frame set: the slot's own and the dimming
    private const int SlotFrame = QuickSpellPanel.SlotFrame;
    private const int DimFrame = QuickSpellPanel.DimFrame;

    // the kinds mask that takes the powers of every kind
    private const int AnyPowerKind = 7;

    private const int ClassGroupAt = 18;
    private const int ClassGroupMask = 0xF;

    // the group picture: the control of the list index 0x22 (0x2BEF), the callback it takes (sub_90A02 exe 0x894E2), and the ICON chunks of the groups
    private const int GroupPictureIndex = 0x22;
    private const int GroupPictureControl = ScreenWindow.FirstListControl + GroupPictureIndex;
    private const uint GroupPictureCallback = 0x894E2;
    private const int ListCallbackMask = 0x66;
    private const int FirstGroupIcon = 0xBE4;

    /// <summary>The world whose spell screen it is.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    private SpellScreenState State => World.SpellScreenState;

    private ScreenWindow Window => World.ScreenWindow;

    private IPartyPresentation Presentation => World.PartyPresentation;

    /// <summary>
    /// Builds the list of the member's screen and draws it: a priest or wizard list takes the member's castable spells of the level the screen is on, a psionic
    /// list the powers of the member's group; each entry's icon is drawn in a slot frame and the frame that dims it is drawn over an entry that cannot be used now.
    /// </summary>
    // orig: sub_90C36 exe 0x89716 (mechanical asm): the count DS:9B84 is cleared; the kind DS:4AE8 + slot 1 or 2 lists the spells sub_67F02 (SpellLists.Casting)
    // gives for the kind and the level byte DS:4AE0 or DS:4AE4 + slot, kind 3 the powers sub_90F6F (SpellScreenRules.ListPowers) gives for the group DS:9CE2 + slot
    // and every kind, into DS:9B86; DS:9CE0 takes the count. For each entry below 0x23 and the count: the ICON of 0x5208 (kinds 1, 2) or 0xBB8 (kind 3) plus the
    // entry is read, and with none the entry is skipped; sub_90BDC (ScreenWindow.DrawListIcon) draws the frame set's frame 2 (mode 0) and the icon (mode 1), both
    // without a flush; the entry is dimmed with frame 6 when: kind 3 and sub_66AE0 (PsionicPermission.CanStart) refuses; or kind 1 or 2 and the slot's counter of the
    // level (DS:4B08 or DS:4B11 + 30 * slot + the level byte) is 0; or, for kind 1 and 2 only, sub_9106D (SpellScreenRules.IsOutOfPlay) holds; or the world is in
    // combat (377E:0019) and the member has acted (37BD:00AF + slot)
    // C: the level bytes are signed (cbw) when they index the counters; the compare with the count is signed
    // DIVERGENCE: the lists are the world's, copied into the entries (the powers come as unsigned words); a slot outside the four party slots is not handled
    public void BuildList()
    {
        var state = State;
        var slot = World.Inventory.State.SelectedActor;
        var kind = state.Kind[slot];
        state.Count = 0;
        if (kind != SpellScreenState.NoList)
        {
            state.Count = kind switch
            {
                SpellScreenState.PriestSpells => (short)World.SpellLists.Casting(slot, state.Entries, SpellScreenState.PriestSpells, state.PriestLevel[slot]),
                SpellScreenState.WizardSpells => (short)World.SpellLists.Casting(slot, state.Entries, SpellScreenState.WizardSpells, state.WizardLevel[slot]),
                SpellScreenState.PsionicPowers => ListPowers(slot, state),
                _ => 0,
            };
        }
        state.Listed = state.Count;
        for (var index = 0; index < state.Count && index < IconSlots; index++)
        {
            var entry = state.Entries[index];
            var icon = kind switch
            {
                SpellScreenState.PriestSpells or SpellScreenState.WizardSpells => Presentation.LoadIcon(entry + FirstSpellIcon),
                SpellScreenState.PsionicPowers => Presentation.LoadIcon(entry + FirstPsionicIcon),
                _ => null,
            };
            if (icon is null)
            {
                continue;
            }
            Window.DrawListIcon(ScreenWindow.AtPoint, Window.Frames, index, SlotFrame, present: false);
            Window.DrawListIcon(ScreenWindow.OnePixelIn, icon, index, 0, present: false);
            if (Dimmed(slot, kind, entry, state))
            {
                Window.DrawListIcon(ScreenWindow.AtPoint, Window.Frames, index, DimFrame, present: false);
            }
        }
    }

    // the powers of the slot's group, every kind: the world's list copied into the entries
    private short ListPowers(int slot, SpellScreenState state)
    {
        var powers = new ushort[SpellScreenRules.FullLimit];
        var count = World.SpellScreens.ListPowers(slot, state.PowerGroup[slot], AnyPowerKind, powers);
        for (var i = 0; i < count && i < state.Entries.Length; i++)
        {
            state.Entries[i] = (short)powers[i];
        }
        return (short)count;
    }

    // whether an entry cannot be used now: the tests in the order the original makes them
    private bool Dimmed(int slot, byte kind, int entry, SpellScreenState state)
    {
        if (kind == SpellScreenState.PsionicPowers && !World.Psionics.CanStart(slot, entry))
        {
            return true;
        }
        if (kind == SpellScreenState.PriestSpells && Counter(QuickSpellPanel.FirstKindCounters, slot, (sbyte)state.PriestLevel[slot]) == 0)
        {
            return true;
        }
        if (kind == SpellScreenState.WizardSpells && Counter(QuickSpellPanel.SecondKindCounters, slot, (sbyte)state.WizardLevel[slot]) == 0)
        {
            return true;
        }
        if (kind != SpellScreenState.PsionicPowers && World.SpellScreens.IsOutOfPlay(slot))
        {
            return true;
        }
        return World.Registers.Mode != 0 && World.CombatState.Acted[slot] != 0;
    }

    private int Counter(int first, int slot, int level) => World.ItemUse.MemoryByte(first + slot * RestCache.Stride + level);

    /// <summary>
    /// Draws the picture of the member's class group (the screen's control 0x2BEF): the control takes the group picture's callback and the picture is drawn in a
    /// slot frame; a member with no class group clears the control's callback and draws nothing.
    /// </summary>
    // orig: sub_90E79 exe 0x89959 (mechanical asm): the character record DS:119C; its word +16 not 0 gives the group DS:9B82 = word +18 & 0xF, else 0; with a group,
    // the jump table at overlay 198:1CDF sets the ICON id DS:9CDE to 0xBE4, 0xBE5, 0xBE6 and 0xBE7 for the groups 1, 2, 4 and 8 and leaves it for any other; sub_6BD48
    // (GuiControls.SetControlData) gives the control 0x2BEF of the window 40BC:0000 the callback 4319:0048 (sub_90A02 exe 0x894E2) and the mask 0x66; the ICON
    // DS:9CDE is read into DS:30F4 when that is empty; sub_90BDC draws the frame set's frame 2 and then the icon (mode 1, frame 0) at the list index DS:30F8 (0x22),
    // both without a flush. Without a group the control's callback is cleared (SetControlData with 0 and 0)
    // C: DS:30F8 is initialised data (0x22) that nothing in the overlays writes; it is a constant here
    // C: the picture is read once and kept (sub_90E79 also loads DS:30F4 only when it is empty), so a member of another group is shown the first member's picture until the screen frees it
    // DIVERGENCE: the character record is the selected member's (the original keeps its far pointer in DS:119C)
    public void DrawGroupPicture()
    {
        var state = State;
        var character = World.CombatRecords.Character(World.Inventory.State.SelectedActor);
        state.GroupId = CombatRecords.Word(character, CombatRecords.CharacterExternalId) != 0 ? (short)(CombatRecords.Word(character, ClassGroupAt) & ClassGroupMask) : (short)0;
        if (state.GroupId == 0)
        {
            GuiControls.SetControlData(Window.Controls, GroupPictureControl, 0, 0);
            return;
        }
        var offset = state.GroupId switch
        {
            1 => 0,
            2 => 1,
            4 => 2,
            8 => 3,
            _ => -1,
        };
        if (offset >= 0)
        {
            state.GroupIconId = (short)(FirstGroupIcon + offset);
        }
        GuiControls.SetControlData(Window.Controls, GroupPictureControl, GroupPictureCallback, ListCallbackMask);
        state.GroupIcon ??= Presentation.LoadIcon((ushort)state.GroupIconId);
        Window.DrawListIcon(ScreenWindow.AtPoint, Window.Frames, GroupPictureIndex, SlotFrame, present: false);
        Window.DrawListIcon(ScreenWindow.OnePixelIn, state.GroupIcon, GroupPictureIndex, 0, present: false);
    }
}
