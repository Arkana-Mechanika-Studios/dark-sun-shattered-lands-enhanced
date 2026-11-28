using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.World.Inventory;

// The item details window (overlay 200): its state cells, the opener, the closer, the display toggle and the use control with its routes.
public sealed partial class ItemUse
{
    /// <summary>The details window's use button.</summary>
    public const int UseControl = 0x3BC9;

    /// <summary>The details window's display toggle button.</summary>
    public const int ToggleControl = 0x3BC8;

    /// <summary>The details window's item art control.</summary>
    public const int ArtControl = ScreenIds.ArtControl;

    private const int FirstScriptItem = 0x754D;
    private const int LastScriptItem = 0x7917;
    private const int FirstFoodItem = 0x7929;
    private const int LastFoodItem = 0x7940;
    private const int FirstLearnItem = 0x578;
    private const int LastLearnItem = 0x5DB;
    private const int FirstPsionicPower = 0x8A;
    private const int FirstHiddenPower = 0xAC;
    private const int FirstRecalculation = 0xC4;
    private const int PspRestore = 248;
    private const int CastLevel = 6;
    private const int SlotClass = 9;

    /// <summary>The item the details window shows; -1 when it is closed.</summary>
    // orig: DS:33BC (word)
    public short DetailsItem { get => State.DetailsItem; set => State.DetailsItem = value; }

    /// <summary>The display toggle: 1 normally, 0 for the alternate display.</summary>
    // orig: DS:0846 (word)
    public short DetailsToggle { get => State.DetailsToggle; set => State.DetailsToggle = value; }

    /// <summary>The use flag the window was opened with (kept only while the scene mode is 2).</summary>
    // orig: DS:9CF6 (word)
    public short DetailsUse { get => State.DetailsUse; set => State.DetailsUse = value; }

    /// <summary>The raw position the window was asked for.</summary>
    // orig: DS:9CF4 (x), DS:9CF2 (y)
    public (int X, int Y) DetailsPosition { get; private set; }

    /// <summary>Whether the details window is open (the pointer 40DF:0000 is not null).</summary>
    public bool DetailsOpen { get; private set; }

    /// <summary>Whether DS:40DF holds a window: the details window, or the description window sub_936D6 keeps in the same cell.</summary>
    public bool DetailsWindowHeld => DetailsOpen || Presentation.DescriptionOpen;

    /// <summary>Whether the use button was last enabled (state 0 of the button state routine).</summary>
    public bool UseEnabled { get; private set; }

    /// <summary>Whether the toggle button is enabled (it starts enabled).</summary>
    public bool ToggleEnabled { get; private set; } = true;

    /// <summary>Opens the details of an item (item pool index, position, use flag).</summary>
    // orig: sub_91FC0 exe 0x8AEE0 (mechanical asm): DS:0846 = 1; the use flag survives only while the scene mode (DS:0BC9) is 2; DS:9CF6 = flag;
    // DS:33BC = item; the window 0x3C8E is made; the use button 0x3BC9 is disabled when the flag is 0, else enabled by the rules of EnableUse; the
    // display toggle 0x3BC8 is disabled for an item with no template slot class and no context byte (or a template out of range)
    // C: two reads index the ITEM pool by the TEMPLATE index (the original's source expression; the practical range is not known): kept
    public void OpenDetails(int item, int x, int y, int useFlag)
    {
        DetailsToggle = 1;
        if (World.SceneMode != 2)
        {
            useFlag = 0;
        }
        DetailsUse = (short)useFlag;
        DetailsPosition = (x, y);
        // orig: DS:33BC = item comes before the window is made (the window's hooks read it)
        DetailsItem = (short)item;
        Presentation.OpenDetailsWindow(item, x, y);
        DetailsOpen = true;
        var record = World.CombatRecords.Item(item);
        var template = (ushort)CombatRecords.Word(record, CombatRecords.ItemType);
        SetUse(EnableUse(item));
        var disableToggle = template >= ItemUse.NoIndex
            || (World.CombatRecords.Template(template)[SlotClass] == 0 && (sbyte)record[CombatRecords.ItemSpecial] == 0);
        if (disableToggle)
        {
            ToggleEnabled = false;
            Presentation.SetDetailsButton(ToggleControl, false);
        }
        Presentation.SetPrompt(GuiCursorResource.Default, 1);
    }

    private void SetUse(bool enabled)
    {
        UseEnabled = enabled;
        Presentation.SetDetailsButton(UseControl, enabled);
    }

    /// <summary>Closes the item details.</summary>
    // orig: sub_92316 exe 0x8B236 (matched): the window is freed and DS:33BC = -1; the character inventory's window and the six-cell container's are
    // redrawn when open
    public void CloseDetails()
    {
        if (DetailsOpen)
        {
            Presentation.CloseDetailsWindow();
        }
        else if (Presentation.DescriptionOpen)
        {
            // orig: sub_92316 frees the window DS:40DF holds, and sub_936D6 keeps the description window there too (native sweeps/windows/cr16-wind15503-w4: the
            // description closed by sub_92316)
            // BUG (changed): over the scene the original repaints nothing where the window was (only the inventory's and the container's windows are drawn again), so its text stays on
            // the screen until the view is redrawn there; the host composes the whole view each frame, so the scene shows again at once
            Presentation.CloseDescription();
        }
        DetailsOpen = false;
        DetailsItem = -1;
        if (World.Containers.IsOpen)
        {
            Presentation.RedrawContainer();
        }
    }

    /// <summary>Whether the use button is enabled for an item, by the rules of the opener and of the toggle.</summary>
    // orig: sub_91FC0 exe 0x8AEE0 (links 0194 = enable, 02C7 = disable) and the same sequence in sub_92390 (the toggle): no use flag disables; an
    // external id of 30029..30999 or 31017..31040 enables; no context byte disables; a descriptor (context - 1) of 0xC4 or more disables; a
    // template out of range or without a slot class enables; a descriptor whose first byte has low bits 1 disables; so does a negative tail byte
    // (read from the item row of the TEMPLATE index: the original's expression) with low bits 0; slot classes 12, 11 and 5 disable; else enabled
    // UNCERTAIN: the descriptor's first byte is the power record's byte 0
    public bool EnableUse(int item)
    {
        if (DetailsUse == 0)
        {
            return false;
        }
        var record = World.CombatRecords.Item(item);
        var external = ExternalId(record);
        if (external is >= FirstScriptItem and <= LastScriptItem || external is >= FirstFoodItem and <= LastFoodItem)
        {
            return true;
        }
        if (record[CombatRecords.ItemSpecial] == 0)
        {
            return false;
        }
        var descriptor = (byte)(record[CombatRecords.ItemSpecial] - 1);
        if (descriptor >= FirstRecalculation)
        {
            return false;
        }
        var template = (ushort)CombatRecords.Word(record, CombatRecords.ItemType);
        if (template >= ItemUse.NoIndex)
        {
            return true;
        }
        var slotClass = World.CombatRecords.Template(template)[SlotClass];
        if (slotClass == 0)
        {
            return true;
        }
        var low = (PowerRecord(descriptor)[0]) & 3;
        if (low == 1)
        {
            return false;
        }
        if ((sbyte)ItemByteOfTemplateIndex(template, CombatRecords.ItemEnchant) < 0 && low == 0)
        {
            return false;
        }
        return slotClass is not (0xC or 0xB or 5);
    }

    // the original's item-row read with a template index; a row past the pool reads as zero (UNCERTAIN: the original reads what follows the pool)
    private byte ItemByteOfTemplateIndex(int row, int offset)
    {
        var pool = World.Objects.Pool(ObjectKind.Item);
        var stride = World.Objects.Layout.Stride(ObjectKind.Item);
        var at = row * stride + offset;
        return pool is not null && at < pool.Length ? pool[at] : (byte)0;
    }

    private ReadOnlySpan<byte> PowerRecord(int descriptor) =>
        (World.PowerTable ?? throw new InvalidOperationException("The power table is not loaded.")).Record(descriptor);

    private static int ExternalId(ReadOnlySpan<byte> item)
    {
        var id = CombatRecords.Word(item, CombatRecords.ItemId);
        return id < 0 ? (short)-id : id;
    }

    /// <summary>The prompt a counter value (less one) names, as the details window computes it for the targeting text.</summary>
    // orig: sub_92390 exe 0x8B2B0 (link 05C5..05ED): unsigned below 0x8A adds 0x5208, below 0xAC adds 0xB2E, else 0x2B5F
    private static int PromptOf(ushort counterLess)
    {
        return counterLess < FirstPsionicPower ? counterLess + FirstPsionicPrompt : counterLess < FirstHiddenPower ? counterLess + FirstPlainPrompt : NoPrompt;
    }

    /// <summary>
    /// The details window's callback: a 12-word GUI message (word 0 the kind, word 1 the control, word 2 the action, word 9 the modifier).
    /// Returns the original's AX: -1 for kind 1 (close), else 0.
    /// </summary>
    // orig: sub_92390 exe 0x8B2B0: kind 1 closes; kind 5 on the art control 0x3B60 closes (the left button coming up) or describes the item (0x80, when the
    // display toggle is nonzero and the item has a context byte or is a script item); kind 2 on 0x3BC8 toggles the display and on 0x3BC9 uses
    public int DetailsCallback(ReadOnlySpan<short> message)
    {
        var (kind, control, action) = (message[0], (ushort)message[1], (ushort)message[2]);
        if (kind == GuiEvent.Close)
        {
            CloseDetails();
            return -1;
        }
        if (kind == GuiEvent.Five)
        {
            if (control != ArtControl)
            {
                return 0;
            }
            if (action == GuiPointerAction.Release)
            {
                CloseDetails();
            }
            else if (action == GuiPointerAction.RightRelease)
            {
                Describe();
            }
            return 0;
        }
        if (kind != GuiEvent.Control)
        {
            return 0;
        }
        if (control == ToggleControl)
        {
            Toggle();
        }
        else if (control == UseControl)
        {
            Use(message.Length > 9 ? message[9] : 0);
        }
        return 0;
    }

    // the right click on the item art: the item's description when the toggle is on and the item has a context byte or is a script item
    private void Describe()
    {
        var item = DetailsItem;
        var record = World.CombatRecords.Item(item);
        var external = ExternalId(record);
        CloseDetails();
        if (DetailsToggle == 0)
        {
            return;
        }
        if (record[CombatRecords.ItemSpecial] != 0 || external is >= FirstScriptItem and <= LastScriptItem)
        {
            Presentation.DescribeItem(ItemCounterByte(item));
        }
    }

    // orig: sub_92390 link 012F..02B4: the toggle flips; the alternate display (toggle 0) recomputes the use button
    private void Toggle()
    {
        DetailsToggle = (short)(DetailsToggle == 0 ? 1 : 0);
        if (DetailsToggle == 0)
        {
            SetUse(EnableUse(DetailsItem));
        }
        Presentation.RedrawDetails(DetailsToggle == 0);
    }

    /// <summary>The details window's use control: activates the item by its route (immediate, portrait or world targeting).</summary>
    // orig: sub_92390 exe 0x8B2B0, control 0x3BC9 (word 9 the modifier; link 02C1): a modifier of 8 or more only describes the item (sub_936D6
    // with its counter word); otherwise the window closes and: an external id of 30029..30999 runs the item's script (039D:08AA flag 0x10, the
    // inventory and statistics screens closed, the world resumed) or is [NothingHappens]; ids 1400..1499 teach a spell or a psionic power;
    // any other item takes its descriptor (context - 1): the immediate route casts on the selected actor (level 6, auxiliary 1, display 0, a
    // zeroed repeat byte; descriptors from 248 restore the PSP from the character record instead), the portrait route (target kind 3 or 5)
    // waits for a portrait (DS:4AF5 / 4AF7), the others close the screens and enter the world targeting
    public void Use(int modifier)
    {
        var item = DetailsItem;
        var record = World.CombatRecords.Item(item);
        var external = ExternalId(record);
        var selected = World.Inventory.State.SelectedActor;
        if ((ushort)modifier >= 8)
        {
            CloseDetails();
            var counter = TemplateHasFlag2(record) ? record[CombatRecords.ItemCooldown] : CombatRecords.Word(record, CombatRecords.ItemCount);
            Presentation.DescribeItem(counter);
            return;
        }
        CloseDetails();
        if (external is >= FirstScriptItem and <= LastScriptItem && RunScriptItem(item, selected))
        {
            return;
        }
        if ((sbyte)record[CombatRecords.ItemSpecial] == 0)
        {
            Presentation.Message(NothingHappens);
            return;
        }
        var descriptor = (byte)(record[CombatRecords.ItemSpecial] - 1);
        if (external is >= FirstLearnItem and <= LastLearnItem)
        {
            Learn(item, selected, descriptor);
            return;
        }
        UseDescriptor(item, selected, descriptor, external, record);
    }

    private static string NothingHappens => OriginalText.Get(OriginalMessage.NothingHappens);

    // orig: sub_92390 link 0317..03C3: the temporary catalog entry (3972:0C36 + 3 * handle: kind 1, the item), the flags 039D:08AA; bit 0x10 closes
    // the screens, resumes the world, selects the actor and runs the item's script (039D:0319)
    // C: the temporary handle 3972:000C is ScratchHandle (0x20A)
    private bool RunScriptItem(int item, int selected)
    {
        World.Objects.SetEntry(ScratchHandle, ObjectKind.Item, item);
        if ((Services.ObjectFlags(ScratchHandle) & 0x10) == 0)
        {
            return false;
        }
        Screens.CloseInventory();
        Screens.CloseStatistics();
        World.ResumeScene();
        World.Flow.End.SelectMember(selected, true);
        if (!Services.RunItemScript(ScratchHandle, World.CombatInput.ActiveActor))
        {
            Presentation.Message(NothingHappens);
        }
        return true;
    }

    /// <summary>The catalog handle the item scripts and use-with calls put the item under (the word 3972:000C): 0x20A, past the script engine's own reference handle 0x208.</summary>
    // orig: the start-up sub_6AA78 -> sub_742A5 (ovl_173/sub_742a5.c, the reset of ObjectStore) sets 3972:000C = 0x20A (and 4356:5378 = 0x208, 3781:035F = 0x209, 4356:179E = 0x20B);
    // the executable's image holds 9999 until then
    public int ScratchHandle { get; set; } = TemporaryItemHandle;

    private const int TemporaryItemHandle = 0x20A;

    // orig: sub_92390 link 03FC..0560: ids 1400..1499 teach a spell (descriptor below 0x8A), a psionic discipline (0x8A..0xAB) or nothing
    private void Learn(int item, int selected, byte descriptor)
    {
        if (descriptor < FirstPsionicPower)
        {
            if (!Services.CanLearnSpell(selected, descriptor))
            {
                Presentation.Message(OriginalText.Get(OriginalMessage.SpellAlreadyKnown));
                return;
            }
            Services.LearnSpell(selected, descriptor);
            RemoveOwned(selected, item);
            Screens.RefreshInventory(selected);
            Presentation.Message(OriginalText.Get(OriginalMessage.SpellLearned));
            return;
        }
        if (descriptor >= FirstHiddenPower)
        {
            Presentation.Message(OriginalText.Get(OriginalMessage.CannotLearnFromItem));
            return;
        }
        var power = descriptor - FirstPsionicPower;
        string text;
        if (Services.KnowsPsionic(selected, power))
        {
            var level = Services.EnhancePsionic(selected, power);
            text = $"{Services.PowerName(power)} ENHANCED TO {level}";
        }
        else
        {
            Services.LearnPsionic(selected, power);
            text = $"{Services.PowerName(power)} LEARNED";
        }
        RemoveOwned(selected, item);
        Screens.RefreshInventory(selected);
        Presentation.Message(text);
    }

    // the three routes of an ordinary item
    private void UseDescriptor(int item, int selected, byte descriptor, int external, ReadOnlySpan<byte> record)
    {
        var text = PromptOf((ushort)((TemplateHasFlag2(record) ? record[CombatRecords.ItemCooldown] : (ushort)CombatRecords.Word(record, CombatRecords.ItemCount)) - 1));
        Presentation.SetPrompt(text, 1);
        var immediate = descriptor >= FirstRecalculation;
        if (!immediate)
        {
            var kind = PowerRecord(descriptor)[12];
            immediate = kind is 0 or 7 || external is >= FirstFoodItem and <= LastFoodItem;
        }
        if (immediate)
        {
            PortraitPending = 0;
            if (descriptor >= PspRestore)
            {
                var psp = CombatRecords.Word(World.CombatRecords.Character(selected), 12);
                CombatRecords.SetWord(World.CombatRecords.Combatant(selected), CombatRecords.PsionicPoints, psp);
            }
            else
            {
                World.Powers.Cast(new CastRequest(selected, selected, descriptor, CastLevel, 0, 0, 0, 0, new Powers.RepeatCounter(), 1, 0));
            }
            SetContext((byte)selected, ItemMode, item);
            Finalize(1);
            // orig: sub_92390 (0x92A5E) shows the character window again (sub_364D8 on DS:4704) after the context is finalized: the screen's hooks rebuild and redraw the cells, so
            // an item used up is gone from the graph and the cell map at once (the recording of the fruit)
            Screens.RefreshInventory(selected);
            Presentation.SetPrompt(GuiCursorResource.Default, 1);
            return;
        }
        var targetKind = PowerRecord(descriptor)[12];
        if (targetKind is 3 or 5)
        {
            World.Flow.End.SelectMember(selected, false);
            SetContext((byte)selected, ItemMode, item);
            PendingDescriptor = descriptor;
            PortraitPending = 1;
            return;
        }
        World.Engine.Input.ControlMode = 5;
        PortraitPending = 0;
        Screens.CloseStatistics();
        Screens.CloseInventory();
        SetContext((byte)selected, ItemMode, item);
        World.ResumeScene();
        World.Flow.End.SelectMember(selected, true);
        World.Targeting.Begin(selected, text, descriptor, 1, CastLevel);
    }
}
