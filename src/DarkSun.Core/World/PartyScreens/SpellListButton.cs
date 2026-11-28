using DarkSun.Core.Frontend;
using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.Powers;
using DarkSun.Core.World.Resting;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// A button of the list on the party's spell and psionic screen: one spell or psionic power of the shown member's list. The pointer on it draws its hover frame and writes
/// the power's name (with the counts left for a spell, with the cost for a psionic power) on the description line; the right button describes the power; the click, once the
/// button is armed, casts the power at once when it needs no target, waits for a portrait when it names a member, or begins the targeting.
/// </summary>
/// <param name="world">the world whose party and screen state it works on</param>
/// <param name="services">what the screen works through (the GUI manager, the cursor, the input queue and the display)</param>
/// <param name="active">the screen's window (the pointer DS:11A4), or null</param>
// orig: overlay 198: sub_90391 exe 0x88E71 (mechanical symbolic assembly read against the disassembly of the executable; the action table 2, 4, 0x20, 0x40, 0x80 at overlay
// offset 0x176E and the jump table behind it read from the player's DSUN.EXE); it is the callback the screen's opener gives the list controls (far 4319:0043, resolved from the
// stub table of the overlay; ScreenHandles.ListButton); the text routines are PrintfFormatter (sub_2D532), SpellLists.NamePointer (sub_68546) and SpellMemory.PowerName
// (sub_677CC); tests: SpellListButtonTests
public sealed class SpellListButton(GameWorld world, ScreenOpenServices services, Func<GuiOpenWindow?> active)
{
    /// <summary>The value the screen's opener stores in the user field of the list buttons: the callback's exe offset.</summary>
    // orig: the far pointer 4319:0043 (sub_90391 exe 0x88E71)
    public const uint Handle = 0x88E71;

    /// <summary>The control of the first list button (0x2BCD); the buttons follow.</summary>
    public const int FirstControl = ScreenWindow.FirstListControl;

    public const int Leave = GuiPointerAction.Leave;
    public const int Click = GuiPointerAction.Release;
    public const int Armed = GuiPointerAction.Press;
    public const int RightPress = GuiPointerAction.RightRelease;

    /// <summary>The frames of the frame set drawn over the button the pointer is on and over the one it left or that was clicked.</summary>
    public const int HoverFrame = 4;
    public const int PlainFrame = 5;

    // the kinds of list the member's screen shows (DS:4AE8): the same cells SpellScreenState holds
    private const byte PriestSpells = SpellScreenState.PriestSpells;
    private const byte WizardSpells = SpellScreenState.WizardSpells;
    private const byte PsionicPowers = SpellScreenState.PsionicPowers;

    // the kinds of power the item use records: the two kinds of spell and the psionic powers
    private const byte FirstSpells = 0;
    private const byte SecondSpells = 1;
    private const byte Psionic = 2;

    // the icons: the first spell, the first psionic power, and the number a psionic power is described and cast from
    private const int FirstSpellIcon = QuickSpellPanel.FirstSpellIcon;
    private const int FirstPsionicIcon = QuickSpellPanel.FirstPsionicIcon;
    private const int FirstPsionic = QuickSpellPanel.FirstPsionic;

    // the data segment: the texts
    private const int PriestFormat = 0x31AF;
    private const int WizardFormat = 0x31ED;
    private const int NoneFormat = 0x31D0;
    private const int SingleText = 0x31CB;
    private const int PluralText = 0x31CD;
    private const int PsionicFormat = 0x3208;
    private const int EmptyText = 0x3112;
    private const int CannotStartNotice = 0x3214;
    private const int NeedRestNotice = 0x322D;
    private const int HitNotice = 0x323E;
    private const int NoCastingNotice = 0x324B;

    // the psionic power with a cost of its own and the power record's bytes
    private const int StrengthCostPower = 0x99;
    private const int StrengthCostBase = 0x18;
    private const int AbilityByte = 0;
    private const int CostByte = 1;
    private const int AbilityMask = 7;
    private const int AdjustmentShift = 3;

    // the item use context of a power cast with no target kind, and the kinds of target that wait for a party member or are chosen on the map
    private const int WaitFlag = 1;
    private const int TargetNone = 0;
    private const int TargetCaster = 7;
    private const int TargetMember = 3;
    private const int TargetMemberToo = 5;
    private const int TargetingMode = 5;
    private const int DescriptorCount = 196;
    private const int PsionicRows = 0x8A;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly ScreenOpenServices _services = services ?? throw new ArgumentNullException(nameof(services));
    private readonly Func<GuiOpenWindow?> _active = active ?? throw new ArgumentNullException(nameof(active));

    private SpellScreenState State => _world.SpellScreenState;

    private PartsData Data => _world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    private IWindowCanvas Screen => _world.SpellWindow.Window ?? throw new InvalidOperationException("The spell screen's window is not open (DS:11A4 is null).");

    private bool IsArmed { get => _world.SpellWindow.GroupPictureArmed; set => _world.SpellWindow.GroupPictureArmed = value; }

    // what the button names: the kind of power the item use records, the number of the power (psionic ones from 0x8A), the cursor icon, the text of the description line and the
    // line the leaving pointer writes
    private readonly record struct Line(byte Kind, int Power, int Cursor, string? Text, string Counts);

    /// <summary>
    /// The button's message callback. Nothing happens for a button past the end of the list. The action picks the case: the pointer entering draws the hover frame and writes the
    /// power's name, leaving draws the plain frame and writes the counts again (nothing while the item details are open); the armed action arms the button; the right button
    /// closes the open details and shows the power's description; a click on an armed button refuses a power that cannot be used now with a notice, else uses it.
    /// </summary>
    /// <param name="message">the button's message: the control in word 1 and the action in word 2</param>
    /// <returns>0</returns>
    // orig: sub_90391 exe 0x88E71 (a8 the control, a10 the action): di = the control less 0x2BCD; DS:9CE0 (the list's count, SpellScreenState.Listed) must be above 0 (signed) and
    // above di (signed), else the answer is 0 at once. The list kind DS:4AE8 + the member: 1 (priest spells) and 2 (wizard spells) read the spell DS:9B86 + 2 * di, the cursor icon
    // 0x5208 + the spell and the name sub_68546; the counts line is made with sub_2D532 from the level cell (DS:4AE0 or DS:4AE4 + the member) and the counter DS:4B08 or DS:4B11
    // + 30 * member + level; 3 (psionic powers) reads the power, the icon 0xBB8 + it, the name sub_677CC and the line "name cost-formula cost" (sub_2D532 with DS:3208), and the
    // power becomes the power + 0x8A. The action word is looked up in 2, 4, 0x20, 0x40, 0x80; any other ends with 0
    // C: the count of the list and the index are signed words; a level cell is a signed byte; the line of a psionic power is made of 16-bit words (%u); the item use context holds
    // the kind as a byte
    // UNCERTAIN: the original has no case for a list kind other than 1 to 3: the locals (the power, the cursor icon, the line) are then whatever the stack held, and it goes on to the
    // action; here the power and the cursor are 0, the line is empty and there is no name (the original compares its far pointer with 0 for the name)
    // DIVERGENCE: a control below 0x2BCD gives a negative index in the original, which reads the words below the list; here it is answered with 0. The hold counter
    // (ds_clear_pair_and_increment_0bb8, sub_284FD, replaced.csv) is the host's display refresh
    public int Message(GuiMessage message)
    {
        var state = State;
        var index = (short)(message.ControlId - FirstControl);
        if (state.Listed <= 0 || index >= state.Listed || index < 0 || index >= state.Entries.Length)
        {
            return 0;
        }
        var member = _world.Inventory.State.SelectedActor;
        var line = Describe(member, index);
        switch (message[2])
        {
            case GuiPointerAction.Enter:
                Hover(index, HoverFrame, line.Text);
                break;
            case Leave:
                Hover(index, PlainFrame, line.Kind == Psionic ? Data.Text(EmptyText) : line.Counts);
                break;
            case RightPress:
                RightButton(line);
                break;
            case Armed:
                IsArmed = true;
                break;
            case Click:
                Use(member, index, line);
                break;
        }
        return 0;
    }

    // the kind of list the member shows, what the button at the index names and the lines of text that follow from it
    private Line Describe(int member, int index)
    {
        var state = State;
        var world = _world;
        switch (state.Kind[member])
        {
            case PriestSpells:
            {
                var spell = state.Entries[index];
                return new Line(FirstSpells, spell, spell + FirstSpellIcon, SpellName(spell), SpellCounts(member, first: true));
            }
            case WizardSpells:
            {
                var spell = state.Entries[index];
                return new Line(SecondSpells, spell, spell + FirstSpellIcon, SpellName(spell), SpellCounts(member, first: false));
            }
            case PsionicPowers:
            {
                var power = state.Entries[index];
                var record = world.PowerTable;
                var ability = record?.PsionicRecordByte(power, AbilityByte) ?? 0;
                // the cost of the power with the strength-based cost is 2 * (24 - the strength byte of the combat record, signed), else the cost byte of the record
                var cost = power + PsionicRows == StrengthCostPower
                    ? (ushort)((StrengthCostBase - (sbyte)world.CombatRecords.Combatant(member)[CombatRecords.Abilities]) << 1)
                    : (ushort)(record?.PsionicRecordByte(power, CostByte) ?? 0);
                // the ability score, the signed top five bits of the record's first byte and the power's level, less one
                var score = (ushort)(CombatStats.AbilityScore(world.Objects, member, ability & AbilityMask) + ((sbyte)ability >> AdjustmentShift)
                    + world.Spells.Level(member, power) - 1);
                var text = PrintfFormatter.Format(Data.Text(PsionicFormat), world.Spells.PowerName(power) ?? string.Empty, (int)score, (int)cost);
                return new Line(Psionic, power + PsionicRows, power + FirstPsionicIcon, text, text);
            }
            default:
                return new Line(SecondSpells, 0, 0, null, string.Empty);
        }
    }

    private string SpellName(int spell) => Data.Text(_world.SpellLists.NamePointer(spell));

    // the line of the spells of the member's level left: "n LEVEL l SPELLs TO CAST", or "ZERO LEVEL l SPELLS TO CAST" with none left
    private string SpellCounts(int member, bool first)
    {
        var state = State;
        var level = (sbyte)(first ? state.PriestLevel[member] : state.WizardLevel[member]);
        var left = Counter(first ? QuickSpellPanel.FirstKindCounters : QuickSpellPanel.SecondKindCounters, member, level);
        if (left == 0)
        {
            return PrintfFormatter.Format(Data.Text(NoneFormat), (int)level);
        }
        return PrintfFormatter.Format(Data.Text(first ? PriestFormat : WizardFormat), (int)left, (int)level, Data.Text(left == 1 ? SingleText : PluralText));
    }

    // the counter of a kind of spell at the level the screen shows, for a member
    private byte Counter(int kindAt, int member, int level) => _world.ItemUse.MemoryByte(kindAt + member * RestCache.Stride + level);

    // the pointer on the button: its frame drawn and shown, and a line on the description control (not while the item details are open)
    private void Hover(int index, int frame, string? text)
    {
        if (_world.ItemUse.DetailsOpen)
        {
            return;
        }
        _world.ScreenWindow.DrawListIcon(0, _world.ScreenWindow.Frames, index, frame, present: true);
        if (text is not null)
        {
            _world.HudText.DrawDescription(Screen, HudText.DescriptionControl, text);
        }
    }

    // the right button: the open details are closed and the screen shown again, the power's name is written and its description shown
    private void RightButton(Line line)
    {
        if (_world.ItemUse.DetailsOpen)
        {
            _world.ItemUse.CloseDetails();
            _services.Gui.ShowWindow(_active());
        }
        if (line.Text is not null)
        {
            _world.HudText.DrawDescription(Screen, HudText.DescriptionControl, line.Text);
        }
        (_world.ItemDescriptionWindow ?? throw new InvalidOperationException("The item description window is not set (ItemDescriptionWindow).")).Show(line.Power + 1);
    }

    // a click: only on an armed button, and a notice on the description line when the power cannot be used now
    private void Use(int member, int index, Line line)
    {
        var world = _world;
        if (!IsArmed)
        {
            return;
        }
        var state = State;
        var kind = state.Kind[member];
        string? refusal = null;
        if (kind == PsionicPowers && !world.Psionics.CanStart(member, state.Entries[index]))
        {
            refusal = Data.Text(CannotStartNotice);
        }
        else if ((kind == PriestSpells && Counter(QuickSpellPanel.FirstKindCounters, member, (sbyte)state.PriestLevel[member]) == 0)
            || (kind == WizardSpells && Counter(QuickSpellPanel.SecondKindCounters, member, (sbyte)state.WizardLevel[member]) == 0))
        {
            refusal = Data.Text(NeedRestNotice);
        }
        else if (world.Registers.Mode != 0 && world.CombatState.Acted[member] != 0)
        {
            refusal = Data.Text(HitNotice);
        }
        else if (kind != PsionicPowers && world.SpellScreens.IsOutOfPlay(member))
        {
            refusal = Data.Text(NoCastingNotice);
        }
        if (refusal is not null)
        {
            world.HudText.DrawDescription(Screen, HudText.DescriptionControl, refusal);
            return;
        }
        IsArmed = false;
        world.ScreenWindow.DrawListIcon(0, world.ScreenWindow.Frames, index, PlainFrame, present: false);
        _services.SelectCursor(line.Cursor, WaitFlag);
        _services.Display.Present();
        world.ItemUse.SetContext((byte)member, line.Kind, line.Power);
        var power = line.Power;
        var target = power < DescriptorCount ? new PowerDescriptor(world.PowerTable!.Record(power)).TargetKind : TargetNone;
        if (target is TargetNone or TargetCaster)
        {
            CastAtOnce(member, power);
        }
        else if (target is TargetMember or TargetMemberToo)
        {
            // the power waits for a click on a portrait (the spell screen's message callback casts it there)
            world.ItemUse.PendingDescriptor = (short)power;
            world.ItemUse.PortraitPending = 1;
        }
        else
        {
            BeginTargeting(member, line);
        }
    }

    // a power with no target is cast on its caster, the item use finalized, the input modes that were targeting put back, the screen shown again and, in combat, the screen
    // given up and the world resumed
    // C: the caster's level is asked for the descriptor the pending-portrait word DS:4AF5 holds (the last power that waited for a portrait, 0 before any), not for this power
    private void CastAtOnce(int member, int power)
    {
        var world = _world;
        _services.SelectCursor(ScreenOpening.DefaultCursor, WaitFlag);
        var level = (byte)new PowerEffects(world).CasterLevel(member, world.ItemUse.PendingDescriptor);
        world.Powers.Cast(new CastRequest(member, member, power, level, 0, 0, 0, 0, new RepeatCounter(), 0, 0));
        world.ItemUse.Finalize(1);
        var input = world.Engine.Input;
        if (input.ControlMode == TargetingMode)
        {
            input.ControlMode = 1;
        }
        if (input.UpdateMode == TargetingMode)
        {
            input.UpdateMode = 1;
        }
        _services.Gui.ShowWindow(_active());
        _services.Display.Present();
        if (world.Registers.Mode == 0)
        {
            return;
        }
        world.CombatState.GrantActions(input.CursorSource, 0);
        world.SpellWindow.Close();
        world.ResumeScene();
        _services.Gui.RefreshDisplay();
    }

    // any other kind of target is chosen on the map: the input is flushed, the targeting mode noted, the screen given up, the world resumed and the targeting begun
    // C: only the mode word DS:4C25 is set here (the targeting itself sets DS:11B8)
    private void BeginTargeting(int member, Line line)
    {
        var world = _world;
        _services.Input.FlushInput();
        if (world.Engine.Input.ControlMode != TargetingMode)
        {
            world.Engine.Input.ControlMode = TargetingMode;
        }
        world.SpellWindow.Close();
        world.ResumeScene();
        _services.Gui.RefreshDisplay();
        world.Targeting.Begin(member, line.Cursor, line.Power, 0, (byte)new PowerEffects(world).CasterLevel(member, line.Power));
    }
}
