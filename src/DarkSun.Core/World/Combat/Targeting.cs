namespace DarkSun.Core.World.Combat;

/// <summary>One entry of the power table: 32 bytes the targeting reads (the table itself comes from the game, see <see cref="IPowerTable"/>).</summary>
// orig: the records at (power << 5) + 0x30 of the far segment 3B0 (read by sub_8C6F3, sub_8C76F, sub_8C484, sub_8CA43)
// UNCERTAIN: the names; the fields are named by what the targeting does with them
public readonly ref struct PowerRecord(ReadOnlySpan<byte> bytes)
{
    private readonly ReadOnlySpan<byte> _bytes = bytes;

    /// <summary>The kind of targeting: 1 and 6 pick a point, 2 and 8 two points, 3, 4 and 5 a creature, 7 the caster.</summary>
    // orig: byte +12 (the byte at +0x3C of the segment)
    public byte Kind => _bytes[12];

    /// <summary>The range base: -2 is the whole view (28), -1 touch (8).</summary>
    // orig: word +1 of sub_8C6F3
    public short RangeBase => (short)(_bytes[1] | _bytes[2] << 8);

    /// <summary>The range added per caster level.</summary>
    // orig: byte +3
    public byte RangeStep => _bytes[3];

    /// <summary>The area reach: the base word and the per level byte of sub_8C76F.</summary>
    // orig: word +9 and byte +11
    public short ReachBase => (short)(_bytes[9] | _bytes[10] << 8);

    public byte ReachStep => _bytes[11];

    /// <summary>The index of the condition that doubles the reach, 0xFF for none.</summary>
    // orig: byte +23
    public byte Condition => _bytes[23];
}

/// <summary>The power table and the caster levels the targeting reads, supplied by whoever loads the game's tables.</summary>
// UNCERTAIN: the table lives in a segment (3B0) filled at run time by code not located; no part of it is in the rewrite yet
public interface IPowerTable
{
    /// <summary>The 32-byte record of a power (0 .. 0xAB).</summary>
    ReadOnlySpan<byte> Record(int power);

    /// <summary>The caster's level for a power (sub_6824C).</summary>
    int Level(int caster, int power);

    /// <summary>Whether a condition of the 18-byte table at 3A8 has bits 2..3 equal to 1 (doubles an area's reach).</summary>
    bool DoublesReach(int condition);

    /// <summary>Writes a byte of a descriptor (the damage roll patches a zero divisor in the original's own table); a read-only table ignores it.</summary>
    // orig: sub_7F4F2 exe 0x76DA2 writes byte +29 of the descriptor
    void Patch(int power, int offset, byte value)
    {
    }

    /// <summary>The image of a projectile selector: the word at 3CB4:0000 + 3 * selector (the 48 bytes before the descriptors).</summary>
    // orig: sub_7D86B exe 0x7511B reads es:[3 * selector] of image segment 3CB4
    int ProjectileImage(int selector) => 0;

    /// <summary>A byte of the psionic record of a power in 3FB9 (records of 8: +0 ability and level modifier, +1 cost, +2 the 99 mark).</summary>
    // orig: sub_6766D exe 0x5D59D and sub_66C00 exe 0x5CB30 read 3FB9:8 * power + 0..2 (and 3FB9:0100, record 32)
    byte PsionicRecordByte(int power, int offset) => 0;
}

/// <summary>The geometry of a power's area: whether a cell is a legal target, the cells it covers and the creatures it affects.</summary>
// orig: sub_8C484, sub_8CAAD, sub_8BF00 and the collectors sub_63C62 / sub_63D79 / sub_63F89 / sub_640AC
// DIVERGENCE: not ported (they read the power table and a dozen overlay helpers); the targeting treats every cell as illegal without one
public interface IPowerGeometry
{
    /// <summary>The legality of a cell: -1 or below when illegal, else the target's handle or a code (sub_8C484). The cell may be adjusted.</summary>
    int Legality(int caster, int power, ref int x, ref int y, ref int secondX, ref int secondY);
}

/// <summary>Casts a power at the chosen target (sub_7F9F5 and the effects engine); true when it was cast.</summary>
public interface ICastService
{
    bool Cast(Targeting.TargetingSession descriptor);
}

/// <summary>The cast of the targeting's execution: the dispatcher with the descriptor's words, the real repeat counter and display 1.</summary>
// orig: sub_8BE47 exe 0x845C7 (matched): sub_7F9F5(caster DS:9426, target DS:9424, power DS:9428, level DS:942B, the cell DS:9422 / 9420, the second
// cell DS:941E / 941C, the repeat counter DS:942C, auxiliary DS:9418, display 1); a nonzero result is true. The counter is the descriptor's scratch byte
public sealed class PowerCastService(GameWorld world) : ICastService
{
    public bool Cast(Targeting.TargetingSession descriptor)
    {
        var counter = new Powers.RepeatCounter { Value = (sbyte)descriptor.Scratch };
        var result = world.Powers.Cast(new CastRequest(descriptor.Caster, descriptor.Target, descriptor.Power, descriptor.Level, descriptor.X, descriptor.Y,
            descriptor.SecondX, descriptor.SecondY, counter, descriptor.Aux2, 1));
        descriptor.Scratch = (byte)counter.Value;
        return result != 0;
    }
}

/// <summary>
/// Input mode 5: the targeting of a power or thrown attack. A click-and-cast flow: <c>Begin</c> stores the caster and the power in the session
/// (<see cref="TargetingSession"/>), the host's per-frame call moves the cursor cell and checks whether it is a legal target, a click chooses
/// the target (or the first and second cell of a two-point power) and the cast service casts the power at it; cancelling leaves the mode.
/// The comments below keep the original's DS addresses so each field can be found in the executable.
/// </summary>
// orig: sub_8BCF1 (begin, exe 0x84471), sub_8B820 (click, exe 0x83FA0), sub_8BD72 / sub_8BD95 / sub_8BDB8 (the cell of the click, exe 0x84538), sub_8BE47
// (execute, exe 0x845C7), sub_8BEBF, sub_8BD65 (cancel), sub_8B8CB (per frame, exe 0x8404B), the ranges sub_8C6F3, sub_8C750, sub_8C76F and the mask sub_8CA43;
// the descriptor is DS:9414..942F (docs: none); tests: TargetingTests
public sealed class Targeting(GameWorld world)
{
    private const int NoTarget = -1;
    private const int NoCell = -1;
    private const int DefaultRange = 8;
    private const int WholeView = 28;

    /// <summary>The state of one targeting session (the caster, the power, the chosen cells): DS:9414..942F.</summary>
    public sealed class TargetingSession
    {
        /// <summary>The caster (DS:9426).</summary>
        public int Caster { get; set; }

        /// <summary>The power (DS:9428).</summary>
        public int Power { get; set; }

        /// <summary>The caster's level for it (DS:942B).</summary>
        public byte Level { get; set; }

        /// <summary>The caller's tag of the targeting, the second argument of the start (DS:941A); the spell screens pass the spell-list icon plus a base.</summary>
        public int Aux { get; set; }

        /// <summary>The fourth argument of the start (DS:9418): the auxiliary value the cast hands to the effects engine.</summary>
        public int Aux2 { get; set; }

        /// <summary>The chosen target (DS:9424); -1 for none.</summary>
        public int Target { get; set; } = NoTarget;

        /// <summary>The cell under the cursor in map pixels (DS:9422 and 9420, with the legal-cell words c8dc18 / dabb55).</summary>
        public int X { get; set; } = NoCell;

        public int Y { get; set; } = NoCell;

        /// <summary>The second cell of a two-point power (DS:941E and 941C).</summary>
        public int SecondX { get; set; }

        public int SecondY { get; set; }

        /// <summary>The first point of a two-point power has been chosen (DS:942A).</summary>
        public bool FirstChosen { get; set; }

        /// <summary>The cursor is on a legal cell (DS:942D); the click sound plays on a change.</summary>
        public bool CursorLegal { get; set; }

        /// <summary>The scratch byte passed to the cast (0155D1).</summary>
        public byte Scratch { get; set; }

        /// <summary>The descriptor pointer's offset in image segment 3CB4 (DS:9414): 0x30 + 32 * power once a targeting has begun, 0 before.</summary>
        public int RecordOffset { get; set; }
    }

    /// <summary>The power table; without one nothing can be targeted.</summary>
    public IPowerTable? Powers { get => _powers ?? world.PowerTable; set => _powers = value; }

    private IPowerTable? _powers;

    /// <summary>The geometry of areas; without one every cell is illegal.</summary>
    public IPowerGeometry? Geometry { get; set; }

    /// <summary>The effects engine's cast.</summary>
    public ICastService? Caster { get; set; }

    /// <summary>Plays the cursor's legal / illegal sounds (the resources 65DE94 and 7FD1D1).</summary>
    public Action<bool>? CursorSound { get; set; }

    /// <summary>The keyboard shift flags (sub_4015B): with a shift key down a click casts at a cell that is not legal, and the mask admits every allegiance.</summary>
    public Func<int> ShiftState { get => world.CombatInput.ShiftState; }

    /// <summary>Whether input mode 5 is active.</summary>
    public bool Active { get; private set; }

    /// <summary>The session of the targeting under way.</summary>
    public TargetingSession State { get; private set; } = new();

    /// <summary>Starts a targeting: input mode 5, the descriptor cleared.</summary>
    // orig: sub_8BCF1 exe 0x84471: the descriptor pointer is image 3CB4:0030 + 32 * power; DS:11B8 = DS:4C25 = 5; the arguments stored; target -1; the
    // scratch byte, the first-point flag and the legal-cursor flag cleared; sub_28850(caster, 1) (CombatEnd.SelectMember: the caster becomes the selected
    // party member); the cursor cell -1; sub_8BEBF. The second cell (DS:941C, 941E) is NOT cleared: it keeps what the last targeting left
    public void Begin(int caster, int aux, int power, int aux2, byte level)
    {
        State = new TargetingSession
        {
            Caster = caster, Aux = aux, Power = power, Aux2 = aux2, Level = level, SecondX = State.SecondX, SecondY = State.SecondY, RecordOffset = 0x30 + (power << 5),
        };
        world.Engine.Input.UpdateMode = 5;
        world.Engine.Input.ControlMode = 5;
        Active = true;
        world.Flow.End.SelectMember(caster, true);
        Restart(repeat: true);
    }

    /// <summary>The targeting ends: the item or power use is finalized and the explore mode returns.</summary>
    // orig: sub_8BD65 exe 0x844E5 (matched) is sub_7ADE4(1) alone (ItemUse.Finalize): the context clears and sub_28197(1) puts the input mode back to 1.
    // The descriptor words stay as they were (the wand case's checkpoint 34 still holds the clicked cell)
    // C: a targeting begun with no item or spell context (the finalize then does nothing in the original) returns to mode 1 here; its caller (CombatCommands) sets the walk
    // mode right after, so the result is the same
    public void Cancel(int commit = 1)
    {
        Active = false;
        world.ItemUse.Finalize(commit);
        if (world.Engine.Input.UpdateMode == 5)
        {
            world.Engine.Input.Set(1);
        }
    }

    /// <summary>Whether the right button's cancel of a targeting commits the use (spends the memorised spell, the item's charge and the action).</summary>
    // orig: sub_25A37 exe 0x1AE37, mode 5: sub_7ADE4(0), not the targeting's own cancel sub_8BD65 (which commits)
    // BUG: the cancel never commits, so a power of several shots (Hold Person among them) stopped after its first shot keeps its memorised slot
    internal static bool RightCancelCommits(byte shotsMade, bool fixedMode) =>
        // FIX(multishot-cancel-free): once a shot has been made (the repeat counter above 0) the cancel spends the use as the last shot would
        fixedMode && shotsMade > 0;

    /// <summary>The power's range in pixels: the whole view for -2, touch for -1, else (base + step * level) * 4.</summary>
    // orig: sub_8C6F3 exe 0x84EC3 (matched)
    public int RangeAtLevel(int power, byte level)
    {
        if (power == -1 || Powers is null)
        {
            return 0;
        }
        var record = new PowerRecord(Powers.Record(power));
        return record.RangeBase == -2 ? WholeView : record.RangeBase == -1 ? DefaultRange : (short)((record.RangeBase + record.RangeStep * level) << 2);
    }

    /// <summary>The range of a power for a caster: the range at the caster's level for it.</summary>
    // orig: sub_8C750 exe 0x84F20 (matched; the original returns no value, the call's result is what sub_8C6F3 left in AX)
    public int RangeOf(int caster, int power) => Powers is null ? 0 : RangeAtLevel(power, (byte)Powers.Level(caster, power));

    /// <summary>The reach of a power's area in tiles: 8 for the self and touch kinds, else base + step * level, doubled by a condition.</summary>
    // orig: sub_8C76F exe 0x84F3F (matched)
    public int ReachOf(int power, byte level)
    {
        if (power == -1 || Powers is null)
        {
            return 0;
        }
        var record = new PowerRecord(Powers.Record(power));
        if (record.Kind is 7 or 8 or 3 or 4 or 5)
        {
            return 8;
        }
        var reach = (short)(record.ReachBase + record.ReachStep * level);
        return record.Condition != 0xFF && DoublesReach(record.Condition) ? (short)(reach * 2) : reach;
    }

    // orig: sub_8C76F tests bits 2..3 of byte +5 of the effect visual row (the gate tables read it); a world without them asks the power table
    private bool DoublesReach(int condition) =>
        world.Powers.GateTables is { } tables ? (tables.VisualByte(condition, 5) >> 2 & 3) == 1 : Powers!.DoublesReach(condition);

    /// <summary>The allegiances a power may hit: 7 (all) most of the time, else by kind from the caster's own allegiance.</summary>
    // orig: sub_8CA43 exe 0x85213 (mechanical asm, its jump table at ovl_195:0BA1 read: kinds 3..8 -> allegiance, mask | 4, 7, 7, allegiance, 7): a power of
    // -1 gives 0; the mask is (allegiance & 3) ^ 3; a shift key down (sub_4015B & 3) gives 7 (all); else by kind: 3 and 7 the allegiance as given, 4 the
    // mask with bit 4, the other kinds 7
    // C: the keyboard is read only for a power other than -1
    public byte AllegianceMask(int power, byte allegiance)
    {
        if (power == -1 || Powers is null)
        {
            return 0;
        }
        var mask = (byte)((allegiance & 3) ^ 3);
        if ((ShiftState() & 3) != 0)
        {
            return 7;
        }
        return new PowerRecord(Powers.Record(power)).Kind switch
        {
            3 or 7 => allegiance,
            4 => (byte)(mask | 4),
            _ => 7,
        };
    }

    /// <summary>The click of mode 5, at a point of the map in pixels.</summary>
    // orig: sub_8B820 exe 0x83FA0 (matched): by kind - 1: kinds 3, 4, 5, 1 and 6 take the cell (sub_8BD72) and, when legal, keep it as the second cell;
    // kinds 2 and 8 take the first point, then the second (sub_8BD95); kind 7 and the others nothing; when the cell is not legal the cast is still made
    // only while a shift key is down (sub_4015B & 3), and the execution (sub_8BE47) follows
    public void Click(int x, int y)
    {
        var legal = false;
        var kind = KindOf(State.Power);
        switch (kind)
        {
            case 3 or 4 or 5 or 1 or 6:
                legal = SetCell(x, y);
                if (legal)
                {
                    State.SecondX = State.X;
                    State.SecondY = State.Y;
                }
                break;
            case 2 or 8:
                if (!State.FirstChosen)
                {
                    if (SetCell(x, y))
                    {
                        State.FirstChosen = true;
                    }
                }
                else
                {
                    State.SecondX = x;
                    State.SecondY = y;
                    legal = Validate(x, y);
                }
                break;
        }
        if (!legal && (ShiftState() & 3) == 0)
        {
            return;
        }
        Execute();
    }

    // orig: sub_8BD72 exe 0x844F2 and sub_8BD95 exe 0x84515: the cursor cell is the click, then the validation
    private bool SetCell(int x, int y)
    {
        State.X = x;
        State.Y = y;
        return Validate(x, y);
    }

    /// <summary>Validates a clicked cell against the power; for the creature kinds the chosen target is kept.</summary>
    // orig: sub_8BDB8 exe 0x84538 (matched): sub_8C484 above -1 is legal; for kinds 7, 8, 3, 4, 5 the result is the target (DS:9424)
    private bool Validate(int x, int y)
    {
        var (cx, cy, sx, sy) = (State.X, State.Y, x, y);
        var result = Geometry?.Legality(State.Caster, State.Power, ref cx, ref cy, ref sx, ref sy) ?? -1;
        State.X = cx;
        State.Y = cy;
        if (result <= -1)
        {
            return false;
        }
        if (KindOf(State.Power) is 7 or 8 or 3 or 4 or 5)
        {
            State.Target = result;
        }
        return true;
    }

    /// <summary>Casts the power at the chosen target; a failure cancels the targeting.</summary>
    // orig: sub_8BE47 exe 0x845C7 (matched): redraw (sub_292E1, sub_284FD(1)); in combat the caster's hit marker 37BD:00AF[caster] = 1, indexed by the
    // caster's handle as it stands (the other arrays are indexed by pool index; the maintainers' notes (not published)); sub_7F9F5(...) returns nonzero when cast:
    // sub_8BEBF, else sub_8BD65
    public void Execute()
    {
        world.CombatHost.Redraw();
        if (world.Registers.InCombat)
        {
            if ((uint)State.Caster < CombatState.Pool)
            {
                world.CombatState.Acted[State.Caster] = 1;
            }
        }
        if (Caster?.Cast(State) == true)
        {
            Restart(repeat: true);
        }
        else
        {
            Cancel();
        }
    }

    // orig: sub_8BEBF exe 0x8463F (matched): the first-point flag is cleared; for kind 7 the cell is the caster's own position and sub_8BE47 runs
    // C: sub_8BE47 calls it after every nonzero cast, so a self power of n applications casts n times: the cast's end (PowerEngine.CloseCast) answers 1
    // while the repeat counter (the descriptor's scratch byte 0155D1) is below n - 1 and 0, with the counter reset, after the last, which cancels
    private void Restart(bool repeat)
    {
        State.FirstChosen = false;
        if (repeat && KindOf(State.Power) == 7)
        {
            var (x, y) = world.Actors.CachedPosition(State.Caster);
            State.X = State.SecondX = x;
            State.Y = State.SecondY = y;
            Execute();
        }
    }

    /// <summary>One frame of the targeting: tracks the cursor (map pixels) and reports whether its cell is legal.</summary>
    // orig: sub_8B8CB exe 0x8404B: the cursor cell is the legal-cell word (kinds 1, 3, 4, 5, 6; and the first point of 2 and 8); sub_8C484 above -1 is
    // legal; the click sound plays when legality changes (DS:942D). The area markers it then draws (sub_8CAAD cells, sub_8BF00 affected creatures,
    // sub_1CB7C boxes) are the host's
    public bool Update(int pixelX, int pixelY)
    {
        if (!Active)
        {
            return false;
        }
        var kind = KindOf(State.Power);
        if (kind is 1 or 3 or 4 or 5 or 6 || (kind is 2 or 8 && !State.FirstChosen))
        {
            State.X = pixelX;
            State.Y = pixelY;
        }
        var (cx, cy, sx, sy) = (State.X, State.Y, pixelX, pixelY);
        var legal = (Geometry?.Legality(State.Caster, State.Power, ref cx, ref cy, ref sx, ref sy) ?? -1) > -1;
        if (legal != State.CursorLegal)
        {
            State.CursorLegal = legal;
            CursorSound?.Invoke(legal);
        }
        return legal;
    }

    private int KindOf(int power) => power == -1 || Powers is null ? 0 : new PowerRecord(Powers.Record(power)).Kind;
}
