namespace DarkSun.Core.World.Inventory;

/// <summary>
/// What the item details window and the six-cell container draw and say: windows, buttons, prompts, cursors, messages. The core logic
/// never needs an answer from it; the SDL host (part "sscreens") implements it.
/// </summary>
// orig: the window calls of overlays 158 and 200 (sub_6BCD2 window creation, sub_3A8EA button state, sub_364D8 redraw, sub_6C103 cursor / prompt,
// sub_5FCAE message print, sub_284FD / sub_284BD display flush, gfx_draw_bitmap_checked)
public interface IItemUsePresentation
{
    /// <summary>The item details window (id 0x3C8E) opens for an item at a position (the raw arguments; the original clamps them to its screen).</summary>
    void OpenDetailsWindow(int item, int x, int y) { }

    /// <summary>The details window closes.</summary>
    void CloseDetailsWindow() { }

    /// <summary>A details button (0x3BC9 use, 0x3BC8 the display toggle) is enabled or disabled (sub_3A8EA with state 0 / 1).</summary>
    void SetDetailsButton(int control, bool enabled) { }

    /// <summary>The details window is drawn again, with the display toggle as it now is.</summary>
    void RedrawDetails(bool alternateDisplay) { }

    /// <summary>The item's description is shown (sub_936D6 with the item's counter or quantity).</summary>
    void DescribeItem(int counter) { }

    /// <summary>Whether the description window is open: sub_936D6 keeps it in DS:40DF, the details window's cell.</summary>
    bool DescriptionOpen => false;

    /// <summary>The description window closes.</summary>
    void CloseDescription() { }

    /// <summary>The prompt line / cursor is set (sub_6C103: a resource id and a flag).</summary>
    void SetPrompt(int id, int flag) { }

    /// <summary>A message line is printed (sub_5FCAE).</summary>
    void Message(string text) { }

    /// <summary>The six-cell container window opens for an owner, and the cells are redrawn from <see cref="ContainerInventory.Cells"/>.</summary>
    void OpenContainerWindow(int owner) { }

    /// <summary>The six-cell container window closes.</summary>
    void CloseContainerWindow() { }

    /// <summary>The six-cell container's cells are drawn again.</summary>
    void RedrawContainer() { }
}

/// <summary>The screens an item use closes or reopens, which the screens' owner (part "sscreens") implements.</summary>
// orig: sub_75780 (inventory close, 4265:0048), sub_9199B (statistics close, 431F:002A), sub_76775 (refresh the selected actor's inventory, 4265:0025)
public interface IItemUseScreens
{
    /// <summary>Closes the character statistics screen.</summary>
    void CloseStatistics() { }

    /// <summary>Closes the character inventory screen.</summary>
    void CloseInventory() { }

    /// <summary>Rebuilds and redraws the selected actor's inventory after an item was used up.</summary>
    void RefreshInventory(int actor) { }
}

/// <summary>
/// Services behind the items that run scripts or teach powers, and the use-with scripts, none of which is ported yet. The default
/// implementation reports that honestly.
/// </summary>
// orig: sub_1427A exe 0x967A (object capability flags), sub_13D0F exe 0x910F (use one object with another), sub_13C77 exe 0x9077 (the held item
// is put down), 039D:0319 (exe 0x90E9 + ...) and the learning calls 41E8:0039 / 0043, 41DD:0039 / 005C / 0093 of overlays 160 and 159
public interface IItemUseServices
{
    /// <summary>The capability flags of an object (sub_1427A): bit 0x20 means a use-with script exists.</summary>
    int ObjectFlags(int handle) => throw new NotImplementedException("scontainer: sub_1427A (object capability flags)");

    /// <summary>Runs the use-with script of the held object on a target (sub_13D0F); nonzero when it ran.</summary>
    bool UseWith(int actor, int heldOwner, int target) => throw new NotImplementedException("scontainer: sub_13D0F (use-with scripts)");

    /// <summary>Puts the held item down when the container closes (sub_13C77).</summary>
    void PutDownHeld(int actor, int heldOwner) => throw new NotImplementedException("scontainer: sub_13C77 (held item put down)");

    /// <summary>Runs the script of a script item (039D:0319) for the active actor; nonzero when it ran.</summary>
    bool RunItemScript(int handle, int actor) => throw new NotImplementedException("scontainer: 039D:0319 (item scripts)");

    /// <summary>Whether an actor can learn a spell (sub_6800C: not sub_68065, the spell is not known yet).</summary>
    bool CanLearnSpell(int actor, int spell) => throw new NotImplementedException("scontainer: sub_6800C (learn a spell)");

    /// <summary>Teaches a spell (41E8:0043, overlay 160).</summary>
    void LearnSpell(int actor, int spell) => throw new NotImplementedException("scontainer: 41E8:0043 (learn a spell)");

    /// <summary>Whether an actor already has a psionic discipline (41DD:0039, overlay 159).</summary>
    bool KnowsPsionic(int actor, int power) => throw new NotImplementedException("scontainer: 41DD:0039 (psionic powers)");

    /// <summary>Enhances a known psionic discipline (41DD:005C) and returns its new level (41DD:0093).</summary>
    int EnhancePsionic(int actor, int power) => throw new NotImplementedException("scontainer: 41DD:005C / 0093 (psionic powers)");

    /// <summary>Teaches a psionic discipline (sub_67145).</summary>
    void LearnPsionic(int actor, int power) => throw new NotImplementedException("scontainer: sub_67145 (psionic powers)");

    /// <summary>The name of a power (sub_677CC).</summary>
    string PowerName(int power) => $"power {power}";
}

/// <summary>The default: nothing is drawn, no screens exist, the unported services report themselves.</summary>
public sealed class NullItemUseHost : IItemUsePresentation, IItemUseScreens, IItemUseServices
{
    /// <summary>The shared instance.</summary>
    public static NullItemUseHost Instance { get; } = new();
}
