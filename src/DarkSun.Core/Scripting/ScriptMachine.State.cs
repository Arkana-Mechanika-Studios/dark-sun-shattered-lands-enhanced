namespace DarkSun.Core.Scripting;

/// <summary>A script started while another was paused in a host call: what it started, and the outer script's position at that moment.</summary>
/// <param name="OuterSlot">the IP ring slot the outer script was at</param>
/// <param name="OuterIp">the outer script's instruction pointer there</param>
public sealed record NestedRun(int Chunk, int Entry, int Type, int OuterChunk, int OuterContextDepth, int OuterSlot, int OuterIp);

/// <summary>
/// The script machine's complete internal state, as the original keeps it in its VM segments: for replaying the
/// original's captured function calls (oracle/contracts/script_vm) against the machine.
/// </summary>
internal sealed class ScriptMachineState
{
    /// <summary>The instruction pointers of the context ring.</summary>
    public int[] IpRing { get; init; } = new int[ScriptMachine.RingSize];
    /// <summary>The ring slot in use.</summary>
    public int Slot { get; set; }
    /// <summary>The if depth each ring slot saved.</summary>
    public int[] SavedIfDepths { get; init; } = new int[ScriptMachine.RingSize];
    /// <summary>The compare depth each ring slot saved.</summary>
    public int[] SavedCompareDepths { get; init; } = new int[ScriptMachine.RingSize];
    /// <summary>How many Ifs are open.</summary>
    public int IfDepth { get; set; }
    /// <summary>How many Compare blocks are open.</summary>
    public int CompareDepth { get; set; }
    /// <summary>Whether each open If's test held.</summary>
    public byte[] IfTruth { get; init; } = new byte[ScriptMachine.MaxIfDepth];
    /// <summary>Whether a case of each open Compare matched.</summary>
    public bool[] CaseMatched { get; init; } = new bool[ScriptMachine.MaxCompareDepth];
    /// <summary>The value each open Compare tests.</summary>
    public int[] CompareValues { get; init; } = new int[ScriptMachine.MaxCompareDepth];
    /// <summary>The chunk of each saved context.</summary>
    public int[] ContextChunks { get; init; } = new int[ScriptMachine.MaxContexts];
    /// <summary>The chunk type of each saved context.</summary>
    public int[] ContextTypes { get; init; } = new int[ScriptMachine.MaxContexts];
    /// <summary>How many contexts are saved.</summary>
    public int ContextDepth { get; set; }
    /// <summary>The values of the current parameters.</summary>
    public int[] Parameters { get; init; } = new int[ScriptMachine.ParamCount];
    /// <summary>The cells of the current parameters.</summary>
    public ScriptCell[] ParameterCells { get; init; } = new ScriptCell[ScriptMachine.ParamCount];

    /// <summary>The saved parameter frames, oldest first.</summary>
    public List<(int[] Values, ScriptCell[] Cells)> ParameterFrames { get; init; } = [];

    /// <summary>The cell the last expression's result would be written to.</summary>
    public ScriptCell ResultCell { get; set; }
    /// <summary>Whether the machine was stopped.</summary>
    public bool Stopped { get; set; }
    /// <summary>The nesting count of running scripts.</summary>
    public int InScript { get; set; }
    /// <summary>Whether a trace prefix was read.</summary>
    public bool Traced { get; set; }
    /// <summary>The opcode last dispatched.</summary>
    public byte LastOpcode { get; set; }
    /// <summary>Whether a string operand is followed by a zero byte (set by the host).</summary>
    public bool ZeroFollowsString { get; set; }
    /// <summary>The lock-door cell the scripts set.</summary>
    public bool LockDoor { get; set; }

    /// <summary>The loaded chunk (0 when none).</summary>
    public int ActiveChunk { get; set; }
    /// <summary>The type of the loaded chunk.</summary>
    public int ActiveType { get; set; }
}

/// <summary>The machine's control cells as a host reads them (the playthrough projection): a read-only copy.</summary>
public sealed record ScriptControl(int[] IpRing, int Slot, int IfDepth, int CompareDepth, int ContextDepth, int ParameterDepth, bool Stopped,
    int InScript, bool Traced, byte LastOpcode, bool LockDoor, int ActiveChunk, int ActiveType, bool StorageDirty);

public sealed partial class ScriptMachine
{
    /// <summary>The control cells (see <see cref="ScriptControl"/>).</summary>
    // orig: the VM segment 3781 and the control segment 377C; the loader cache cells have no counterpart
    public ScriptControl Control => new((int[])_ring.Clone(), _slot, _ifDepth, _compareDepth, _contextDepth, _paramFrames.Count, Stopped, InScript,
        Traced, LastOpcode, LockDoor, _code is null ? 0 : _active.Chunk, _code is null ? 0 : _active.Type, Memory.LocalsChanged);

    /// <summary>The machine's state (the variables and accumulator are in <see cref="Memory"/>).</summary>
    internal ScriptMachineState Export() => new()
    {
        IpRing = (int[])_ring.Clone(),
        Slot = _slot,
        SavedIfDepths = (int[])_savedIfDepth.Clone(),
        SavedCompareDepths = (int[])_savedCompareDepth.Clone(),
        IfDepth = _ifDepth,
        CompareDepth = _compareDepth,
        IfTruth = (byte[])_ifTruth.Clone(),
        CaseMatched = (bool[])_caseMatched.Clone(),
        CompareValues = (int[])_compareValues.Clone(),
        ContextChunks = (int[])_contextChunks.Clone(),
        ContextTypes = (int[])_contextTypes.Clone(),
        ContextDepth = _contextDepth,
        Parameters = (int[])_params.Clone(),
        ParameterCells = (ScriptCell[])_parameterCells.Clone(),
        ParameterFrames = [.. _paramFrames.Reverse().Select(f => ((int[])f.Values.Clone(), (ScriptCell[])f.Cells.Clone()))],
        ResultCell = _resultCell,
        Stopped = Stopped,
        InScript = InScript,
        Traced = Traced,
        LastOpcode = LastOpcode,
        ZeroFollowsString = ZeroFollowsString,
        LockDoor = LockDoor,
        ActiveChunk = _code is null ? 0 : _active.Chunk,
        ActiveType = _code is null ? 0 : _active.Type,
    };

    /// <summary>Puts the machine in a state; the active chunk is loaded from the library.</summary>
    internal void Import(ScriptMachineState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.IpRing.CopyTo(_ring, 0);
        _slot = state.Slot;
        state.SavedIfDepths.CopyTo(_savedIfDepth, 0);
        state.SavedCompareDepths.CopyTo(_savedCompareDepth, 0);
        _ifDepth = state.IfDepth;
        _compareDepth = state.CompareDepth;
        state.IfTruth.CopyTo(_ifTruth, 0);
        state.CaseMatched.CopyTo(_caseMatched, 0);
        state.CompareValues.CopyTo(_compareValues, 0);
        state.ContextChunks.CopyTo(_contextChunks, 0);
        state.ContextTypes.CopyTo(_contextTypes, 0);
        _contextDepth = state.ContextDepth;
        state.Parameters.CopyTo(_params, 0);
        state.ParameterCells.CopyTo(_parameterCells, 0);
        _paramFrames.Clear();
        foreach (var (values, cells) in state.ParameterFrames)
        {
            _paramFrames.Push(((int[])values.Clone(), (ScriptCell[])cells.Clone()));
        }
        _resultCell = state.ResultCell;
        Stopped = state.Stopped;
        InScript = state.InScript;
        Traced = state.Traced;
        LastOpcode = state.LastOpcode;
        ZeroFollowsString = state.ZeroFollowsString;
        LockDoor = state.LockDoor;
        // the chunk is installed as it was, without the loader's side effects (clearing the locals)
        _code = state.ActiveChunk == 0 ? null : new ScriptCode(_library.Load(state.ActiveChunk, state.ActiveType)
            ?? throw new InvalidOperationException($"Chunk {state.ActiveChunk} (type {state.ActiveType}) is not in the library."));
        _active = (state.ActiveChunk, state.ActiveType);
    }

    /// <summary>Steps the current IP ring entry one byte on.</summary>
    // orig: vm_advance_ip sub_16A38 exe 0xBE38 matched (++VM_IP_RING[VM_IP_SLOT]); the original then compares the entry with the arena capacity
    // (VM 3781:0313, 10,000) and calls vm_fatal at or past it
    // DIVERGENCE: the capacity check is not made here: the IP is chunk-relative and a read past the chunk is fatal in ScriptCode.At instead
    internal void AdvanceIp() => Ip++;

    /// <summary>Reads the next byte into the last-opcode latch and returns it.</summary>
    // orig: vm_latch_byte sub_16A85 exe 0xBE85 matched (VM_OPCODE = vm_read_byte())
    internal byte LatchByte()
    {
        LastOpcode = ReadByte();
        return LastOpcode;
    }

    /// <summary>Sets the interpreter's stop flag.</summary>
    // orig: vm_set_stop matched (VM 3781:0326 = 1); the exit opcode's handler only calls it (offsets in the header of ScriptMachine.cs)
    internal void SetStop() => Stopped = true;

    /// <summary>Runs one opcode's handler, as the dispatcher would after latching it.</summary>
    internal void Invoke(byte opcode) => Dispatch(opcode);

    /// <summary>Resolves a variable operand whose tag the evaluator has read; its cell becomes the result cell.</summary>
    // orig: vm_resolve_variable exe 0xBEA6 matched (the tag in VM_TAG, the result in VM_TAG and VM_RESULT_SINK)
    internal int ResolveVariable(int tag)
    {
        var (value, cell) = VariableResolver.Resolve(this, tag, Variables, Names);
        _resultCell = cell ?? _resultCell;
        return value;
    }
}
