using DarkSun.Core.Objects;

namespace DarkSun.Core.Scripting;

/// <summary>Where the machine's chunks come from: GPL (type 1) and MAS (type 2) scripts by chunk number.</summary>
public interface IScriptLibrary
{
    /// <returns>the chunk's bytes, or null when it does not exist</returns>
    byte[]? Load(int chunk, int type);
}

/// <summary>
/// The GPL script machine: runs a chunk from an entry point until it stops. The instruction pointer lives in a
/// 50-slot ring (local subroutine calls push a slot), global calls switch chunks through up to 16 contexts, and the
/// If, While and Compare constructs keep their own depth counters, which local calls save and restore.
/// </summary>
// orig: vm_run_gpl exe 0x97D1, vm_execute exe 0x9871, vm_dispatch exe 0x9998, vm_push_ip exe 0x99D5,
// vm_local_ret exe 0x9A60, vm_set_context exe 0x9AC3, vm_pop_context exe 0x9B54, vm_load_chunk exe 0x9BC8,
// vm_get_params exe 0xD57A, vm_save_params exe 0xD5D8, vm_restore_params exe 0xD622 matched; opcode table DS:00C0;
// tests: ScriptMachineTests
// DIVERGENCE: an opcode with no handler (the table slots the game leaves unassigned) raises ScriptUnsupportedException; the original runs a default that reads nothing
// sub_16A38 exe 0xBE38 (gap-audit mapped): ported by AdvanceIp, which carries the orig citation (ScriptMachine.State.cs)
public sealed partial class ScriptMachine : IScriptEvaluation, IInstructionStream
{
    public const int Gpl = 1;
    public const int Mas = 2;
    public const int RingSize = 50;
    public const int MaxContexts = 16;
    /// <summary>How many nested If constructs a chunk may open (the original's array of truth bytes).</summary>
    internal const int MaxIfDepth = 32;

    /// <summary>How many nested Compare constructs a chunk may open.</summary>
    internal const int MaxCompareDepth = 8;

    /// <summary>How many parameters an opcode handler reads (parameters 0..7 and their result cells).</summary>
    internal const int ParamCount = 8;

    private const int ParamFrames = 2;
    private const byte LastOpcodeNumber = 0x80;
    private const byte MenuEnd = 0x4A;
    private const int MaxMenuItems = 25;
    private const int MasterScript = 99;
    private const int MaxFields = 32;
    private const int LastReservedObject = 3;

    private readonly IScriptLibrary _library;
    private readonly IScriptObjects _objects;
    private readonly IScriptText _text;
    private readonly IScriptWorld _world;
    private readonly Func<int> _rand;
    private readonly Action?[] _handlers = new Action?[LastOpcodeNumber + 1];

    private readonly int[] _ring = new int[RingSize];
    private readonly int[] _savedIfDepth = new int[RingSize];
    private readonly int[] _savedCompareDepth = new int[RingSize];
    private int _slot;
    private int _ifDepth;
    private int _compareDepth;

    private readonly int[] _contextChunks = new int[MaxContexts];
    private readonly int[] _contextTypes = new int[MaxContexts];
    private int _contextDepth;
    private ScriptCode? _code;
    private (int Chunk, int Type) _active;

    private readonly byte[] _ifTruth = new byte[MaxIfDepth];
    private readonly bool[] _caseMatched = new bool[MaxCompareDepth];
    private readonly int[] _compareValues = new int[MaxCompareDepth];

    private readonly int[] _params = new int[ParamCount];
    private readonly ScriptCell[] _parameterCells = new ScriptCell[ParamCount];
    private readonly Stack<(int[] Values, ScriptCell[] Cells)> _paramFrames = new();
    private ScriptCell _resultCell = ScriptCell.Accumulator;

    /// <param name="variables">the variables scripts read and write (a new game's are all zero)</param>
    public ScriptMachine(IScriptLibrary library, ScriptHost host, ScriptVariables? variables = null)
    {
        _library = library ?? throw new ArgumentNullException(nameof(library));
        ArgumentNullException.ThrowIfNull(host);
        _objects = host.Objects;
        _text = host.Text;
        _world = host.World;
        _rand = host.Rand;
        Memory = new ScriptMemory(host.Names, variables ?? new ScriptVariables()) { InlineText = _objects.InlineText, InlineMemory = _objects.InlineMemory };
        RegisterHandlers();
    }

    /// <summary>The variables, name slots, accumulator and string buffer the opcodes work on.</summary>
    public ScriptMemory Memory { get; }
    public ScriptVariables Variables => Memory.Variables;
    public IScriptNames Names => Memory.Names;
    public int Accumulator => Memory.Accumulator;

    /// <summary>The interpreter's stop flag: set by the exit opcodes and the failures, and refusing every chunk load while it is set.</summary>
    // orig: VM_STOP (mechanic_item_1a365e), set by vm_set_stop sub_144C9 exe 0x98C9 (VM_STOP = 1) and tested first by vm_load_chunk exe 0x9BC8
    public bool Stopped { get; private set; }

    /// <summary>1 while a script runs; -1 after one ends on Zero or an unimplemented opcode.</summary>
    // orig: VM_IN_SCRIPT 377C:0009
    public int InScript { get; private set; }

    /// <summary>Set by the debug trace opcodes.</summary>
    // orig: VM_TRACE 3781:032B
    public bool Traced { get; private set; }

    /// <summary>Set by the string reader when a string is followed by a 0 byte: the next Zero opcode is skipped.</summary>
    // orig: 377C:0002 (written by the string reader exe 0xC3F6)
    public bool ZeroFollowsString { get; set; }

    /// <summary>Set by LockDoorFlag; cleared when a script run starts.</summary>
    // orig: VM 3781:0325
    // UNCERTAIN: its reader (which door, and when) is not traced yet
    public bool LockDoor { get; private set; }

    /// <summary>The opcode byte read last.</summary>
    // vm_latch_byte exe 0xBE85: the latch LatchByte writes (ScriptMachine.State.cs carries the orig citation)
    public byte LastOpcode { get; private set; }

    /// <inheritdoc/>
    public int Ip
    {
        get => _ring[_slot];
        // orig: vm_set_ip exe 0xCB2F matched (the IP is an unsigned word)
        set => _ring[_slot] = (ushort)value;
    }

    /// <inheritdoc/>
    public byte ReadByte()
    {
        var b = Peek(0);
        AdvanceIp();
        return b;
    }

    /// <inheritdoc/>
    // orig: sub_17219 exe 0xC619 (gap-audit mapped)
    public byte Peek(int ahead) => (_code ?? throw new ScriptFatalException("No script chunk is loaded.")).At(Ip + ahead);

    /// <summary>
    /// The most instructions one <see cref="Run"/> may execute, or null for no limit (the original has none). Tools that run
    /// scripts without a player (surveys) set it, so a script waiting on input or world state cannot run forever.
    /// </summary>
    public long? InstructionLimit { get; set; }

    private long _executed;

    /// <summary>The instructions the current or last top-level run executed (the nested runs of its calls included); a host's step count.</summary>
    public long Executed => _executed;

    /// <summary>How many <see cref="Run"/> calls are active: 1 inside a script, more when a script was started from inside another's
    /// host service (the input dialog's idle frames run the world's idle and visibility scripts).</summary>
    public int RunDepth { get; private set; }

    /// <summary>Called when a script is started while another is paused inside a host call, with what the outer script had at that
    /// moment (the start then overwrites it, as the original's does).</summary>
    public Action<NestedRun>? NestedRunStarted { get; set; }

    /// <summary>Runs a chunk from an entry point to its end, starting from cleared engine state.</summary>
    // C: the original runs only while the game state gate (377C:000B) is 2; callers here check it.
    // orig: vm_run_gpl saves nothing of an outer script. A run started from inside a service call of a running script (the input
    // dialog pumps the world's idle callbacks, which fire scripts) resets the same global cells, installs its own context at ring
    // slot 1 and clears only the stop flag when it ends, so the outer script continues on the state the nested one left (docs/
    // REGION_SESSION.md "Running and finishing a fired script"). The fields here are those cells and are not saved either.
    // DIVERGENCE: only the instruction count of the host's limit is kept across the nested run (the original has no limit)
    public void Run(int chunk, int entry, int type)
    {
        var nested = RunDepth > 0;
        if (nested)
        {
            NestedRunStarted?.Invoke(new NestedRun(chunk, entry, type, _code is null ? 0 : _active.Chunk, _contextDepth, _slot, _ring[_slot]));
        }
        RunDepth++;
        try
        {
            Memory.ClearLocals();
            Stopped = false;
            InScript = 1;
            Traced = false;
            LockDoor = false;
            _contextDepth = 0;
            _slot = 0;
            _ifDepth = 0;
            _compareDepth = 0;
            if (!nested)
            {
                _executed = 0;
            }
            Execute(chunk, entry, type, _slot);
            Stopped = false;
        }
        finally
        {
            RunDepth--;
        }
    }

    /// <summary>Runs a chunk until it returns below the given ring depth or the machine stops.</summary>
    public void Execute(int chunk, int entry, int type, int depth)
    {
        if (chunk == 0 || Stopped)
        {
            return;
        }
        SetContext(chunk, entry, type);
        while (_slot >= depth && !Stopped)
        {
            if (++_executed > InstructionLimit)
            {
                throw new ScriptLimitException($"The script ran past its limit of {InstructionLimit} instructions.");
            }
            Dispatch(LatchByte());
        }
    }

    /// <summary>Runs one opcode as part of an expression, with the parameters saved and restored around it.</summary>
    public void RunForResult(byte opcode)
    {
        SaveParams();
        LastOpcode = opcode;
        Dispatch(opcode);
        RestoreParams();
    }

    /// <summary>Pushes a copy of the current parameters and their cells (at most two frames deep).</summary>
    // orig: vm_save_params sub_181D8 exe 0xD5D8 matched (the parameter array copied to frame DEPTH, depth +1; a third frame is vm_fatal)
    internal void SaveParams()
    {
        if (_paramFrames.Count >= ParamFrames)
        {
            throw new ScriptFatalException("Script parameter frames overflow.");
        }
        _paramFrames.Push(((int[])_params.Clone(), (ScriptCell[])_parameterCells.Clone()));
    }

    /// <summary>Pops the last saved parameters back as the current ones.</summary>
    // orig: vm_restore_params sub_18222 exe 0xD622 matched (depth -1, the frame copied back to the parameter array; depth 0 is vm_fatal)
    internal void RestoreParams()
    {
        if (_paramFrames.Count == 0)
        {
            throw new ScriptFatalException("Script parameter frames underflow.");
        }
        var (values, cells) = _paramFrames.Pop();
        values.CopyTo(_params, 0);
        cells.CopyTo(_parameterCells, 0);
    }

    /// <summary>A string operand into the string buffer (see <see cref="StringOperandKind"/>); any other
    /// kind byte is left unread and the buffer unchanged.</summary>
    // orig: exe 0xC387
    public void ReadString()
    {
        var buffer = Memory.StringBuffer;
        switch (Peek(0))
        {
            case 1:
                Ip++;
                // orig: exe 0xD07D (sub_17C7D): strcpy of the text at 377E:0000, then strcat of the object's name; 377E:0000 holds the executable's initial
                // text up to its terminator in every native observation (the recorded-entry entry states of exe 0xD07D, the regeneration stages' read vm_text_sha256, the hash of those executable bytes)
                var name = (byte[])[.. System.Text.Encoding.Latin1.GetBytes(DarkSun.Core.Text.OriginalText.Get(DarkSun.Core.Text.OriginalMessage.NameStringPrefix)),
                    .. _objects.NameString(Names.Read(ScriptNameSlot.SelectedObject))];
                // DIVERGENCE: the original copies without a bound; a name longer than the buffer is a fatal error here
                if (name.Length >= buffer.Length)
                {
                    throw new ScriptFatalException("Script name string overflows the string buffer.");
                }
                name.CopyTo(buffer, 0);
                buffer[name.Length] = 0;
                break;
            case 2:
                Ip++;
                ScriptText.ReadBytes(this, buffer, _world.Fixed);
                break;
            case 5:
                Ip++;
                // C: only a text that runs to 299 characters touches the flag: set when a 0 byte follows it
                if (!ScriptText.Unpack(this, buffer))
                {
                    ZeroFollowsString = Peek(0) == 0;
                }
                break;
        }
    }

    /// <summary>A complex operand: an object's field, read through the object system (0 if the object is unknown).</summary>
    // orig: exe 0xC656
    // orig: the address of an inline field is a number naming the field's pool and position (ObjectStore.InlineAddress), not a far
    // pointer; the installed scripts use it only as an address (CopyText's source, PrintText's text) and once in an equality test of two
    // such addresses (GPL 26:239), which the number answers as the pointer does (docs/verification/inline-address-scan.json)
    public (int Value, ScriptCell? Cell) ReadComplex()
    {
        var reference = ReadComplexReference();
        var fields = reference?.Fields ?? [];
        var value = reference is var (obj, _) ? _objects.Read(obj, fields) : 0;
        // orig: whether or not the path parsed, a null far pointer 4356:42C8 (no field access has succeeded yet) calls vm_fatal, and the value
        // read is returned without a result cell: a read of a missing object first is a fatal script error (GPL 31:1 on a party with no
        // selected actor, cr16-gpl031-all1)
        if (!_objects.FieldAddressSet)
        {
            if (Fatal is null)
            {
                throw new ScriptFatalException("Script read an object field before any field access succeeded.");
            }
            Fatal(SetStop);
            return (value, null);
        }
        if (reference is null)
        {
            return (0, null);
        }
        // orig: after a successful read of a field whose type has bit 7 set, the returned address becomes the result cell
        // (VM 3781:024D), which string operands then read
        return value != 0 && fields.Length > 0 && _objects.FieldType(fields[^1]) >= ObjectLayout.Inline ? (value, new ScriptCell(CellKind.ObjectText, value))
            : (value, null);
    }

    /// <summary>
    /// An object and a field path: a big-endian word, either an object id (below 0x8000, negated) or 0x8000 plus a name
    /// slot holding an object, then a count and that many field numbers. An unknown slot reads nothing further.
    /// </summary>
    // orig: exe 0xC79C (slots 0x25..0x28, 0x2B, 0x2C)
    private (int Obj, byte[] Fields)? ReadComplexReference()
    {
        int word = ((IInstructionStream)this).ReadWordBe();
        int obj;
        if (word < 0x8000)
        {
            obj = _objects.Find(-word);
        }
        else if (ScriptNameSlot.HoldsObject(word & 0x7FFF))
        {
            obj = (short)Names.Read(word & 0x7FFF);
        }
        else
        {
            return null;
        }
        var count = ReadByte();
        // DIVERGENCE: the original's field buffer holds 32 words and longer paths overrun it; here they are fatal
        if (count > MaxFields)
        {
            throw new ScriptFatalException($"Script field path of {count} fields is longer than 32.");
        }
        var fields = new byte[count];
        for (var i = 0; i < count; i++)
        {
            fields[i] = ReadByte();
        }
        return (obj, fields);
    }

    // orig: sub_145D2 exe 0x99D2 (gap-audit mapped)
    // orig: vm_dispatch (the unpublished byte-exact C reconstruction): an opcode up to 0x80 first goes to the trace hook vm_trace_hook (mechanic_item_N_15a5bb, the far
    // pointer the start-up sub_742A5 sets to the fragment 1A0A:2D80, GameWorld.TraceOpcode), then to its handler
    private void Dispatch(byte opcode)
    {
        if (opcode > LastOpcodeNumber)
        {
            Unimplemented();
            return;
        }
        _world.TraceOpcode(opcode);
        var handler = _handlers[opcode] ?? throw new ScriptUnsupportedException($"Script opcode 0x{opcode:X2} is not ported yet.");
        handler();
    }

    private int Eval() => Evaluate().Value;

    /// <summary>An expression; its result cell stays the machine's current result cell.</summary>
    // orig: vm_eval exe 0xD15F matched (VM_RESULT_SINK is a global the expression leaves set)
    // orig: sub_1815D exe 0xD55D (gap-audit mapped)
    internal (int Value, ScriptCell Cell) Evaluate()
    {
        var result = ExpressionEvaluator.Evaluate(this, this);
        _resultCell = result.Cell;
        return result;
    }

    /// <summary>Evaluates <paramref name="count"/> expressions into the parameters, keeping each result cell beside its value.</summary>
    // orig: vm_get_params sub_1817A exe 0xD57A matched (parameter i = vm_eval(), its result cell kept beside it)
    internal void GetParams(int count)
    {
        for (var i = 0; i < count; i++)
        {
            (_params[i], _parameterCells[i]) = Evaluate();
        }
    }

    /// <summary>Enters a local subroutine: moves to the next ring slot, saves the open If and Compare depths there and sets the instruction pointer.</summary>
    // orig: vm_push_ip sub_145D5 exe 0x99D5 matched (the saved if / compare depths go to the ring slot's arrays, 377C:0003 and :0004)
    internal void PushIp(int ip)
    {
        if (++_slot >= RingSize)
        {
            _slot = 0;
            throw new ScriptFatalException("Script calls nest deeper than the IP ring.");
        }
        _savedIfDepth[_slot] = _ifDepth;
        _savedCompareDepth[_slot] = _compareDepth;
        _ring[_slot] = (ushort)ip;
    }

    /// <summary>Leaves a local subroutine: restores the saved If and Compare depths and drops to the previous ring slot.</summary>
    // orig: sub_15344 exe 0xA744 (gap-audit mapped)
    internal void ReturnLocal()
    {
        _ifDepth = _savedIfDepth[_slot];
        _compareDepth = _savedCompareDepth[_slot];
        if (--_slot < 0)
        {
            throw new ScriptFatalException("Script returns with nothing to return to.");
        }
    }

    /// <summary>Enters a script: saves the chunk and its type as a new context, loads the chunk and starts at the given instruction pointer.</summary>
    internal void SetContext(int chunk, int ip, int type)
    {
        if (Stopped)
        {
            return;
        }
        InScript = 1;
        // BUG: the original has this fault too (the four stub entries named below recurse without end in the game's own data); its 16 contexts overrun and the run ends in vm_fatal.
        // DIVERGENCE: the original writes past its 16 contexts; here that is a fatal error.
        // The survey's four entries that end here (GPL 14:1581, 14:1587, 114:2702 and 114:2708) are two pairs of stubs, a CallGlobal
        // and an ExitScript each, that call each other and which nothing else refers to: recursion without end in the game's own data.
        // The original overruns the context arrays into the VM's neighbouring variables there and ends in vm_fatal at the latest
        // when the IP ring (50 slots) overflows, so this is not a defect of the machine. Native evidence (contracts/sweep/native-followup,
        // the maintainers' notes (not published)): every attempt reaches depth 49; on the desert save 14:1581, 14:1587 and 114:2702
        // return there, the other attempts hit the capture's wall bound (EventLockstepSweepFollowupTests). The overrun writes the type array
        // from 3781:01B9 and the chunk array from 3781:027D into the IP ring (3781:0295), which these managed arrays do not reproduce.
        if (++_contextDepth >= MaxContexts)
        {
            throw new ScriptFatalException("Script global calls nest deeper than 16 contexts.");
        }
        _contextChunks[_contextDepth] = chunk;
        _contextTypes[_contextDepth] = type;
        if (!LoadChunk(chunk, type))
        {
            if (Fatal is null)
            {
                throw new ScriptFatalException($"Script chunk {chunk} (type {type}) does not exist.");
            }
            // orig: vm_set_context (context.c) calls vm_fatal when vm_load_chunk answers 0; the machine is stopped then, so no instruction pointer is pushed
            Fatal(SetStop);
        }
        if (!Stopped)
        {
            PushIp(ip);
        }
    }

    /// <summary>Leaves the current script's context and reloads the chunk of the context below it.</summary>
    // orig: sub_154AD exe 0xA8AD (gap-audit mapped)
    internal void PopContext()
    {
        if (--_contextDepth > 0)
        {
            if (!LoadChunk(_contextChunks[_contextDepth], _contextTypes[_contextDepth]))
            {
                throw new ScriptFatalException($"Script chunk {_contextChunks[_contextDepth]} could not be reloaded.");
            }
        }
        else
        {
            Stopped = true;
        }
        if (!Stopped)
        {
            ReturnLocal();
        }
    }

    /// <summary>The original's fatal script error (vm_fatal, exe 0x525C1 = sub_74EE7): told with the machine's stop; without it a missing chunk ends the run with <see cref="ScriptFatalException"/>.</summary>
    // orig: sub_74EE7 exe 0x6BB57 (ScriptBlockError.Report): windows closed, the notice [BadScriptExit], vm_set_stop, the guest flag cleared; a missing chunk reaches it twice (vm_cache_chunk, then vm_set_context)
    public Action<Action>? Fatal { get; set; }

    /// <summary>Makes a chunk the active code (asking the library only when it differs from the active one); false when it cannot be loaded.</summary>
    // DIVERGENCE: the original caches up to 16 chunks in an arena and evicts the oldest; here the library is asked
    // whenever the active chunk changes.
    internal bool LoadChunk(int chunk, int type)
    {
        if (Stopped)
        {
            return false;
        }
        if (_active == (chunk, type) && _code is not null)
        {
            return true;
        }
        Memory.ClearLocals();
        if (chunk == -1 || type is not (Gpl or Mas))
        {
            return false;
        }
        if (_library.Load(chunk, type) is not { } bytes)
        {
            // orig: vm_cache_chunk (cache_chunk.c) calls vm_fatal when the resource size or read fails, then answers 0 (the caller calls vm_fatal again)
            Fatal?.Invoke(SetStop);
            return false;
        }
        _code = new ScriptCode(bytes);
        _active = (chunk, type);
        if (Exercise.Observer is { } observe)
        {
            observe("script", $"{type}:{chunk}");
        }
        return true;
    }

    // The citations below are the original handlers registered one by one in RegisterHandlers (and shared helpers); each member that is one original function carries its own orig line too.
    // orig: sub_14EEC exe 0xA2EC (gap-audit mapped)
    // orig: sub_14F27 exe 0xA327 (gap-audit mapped)
    // orig: sub_14F85 exe 0xA385 (gap-audit mapped)
    // orig: sub_1516C exe 0xA56C (gap-audit mapped)
    // orig: sub_152AB exe 0xA6AB (gap-audit mapped)
    // orig: sub_152E2 exe 0xA6E2 (gap-audit mapped)
    // orig: sub_152F6 exe 0xA6F6 (gap-audit mapped)
    // orig: sub_15305 exe 0xA705 (gap-audit mapped)
    // orig: sub_1546B exe 0xA86B (gap-audit mapped)
    // orig: sub_15490 exe 0xA890 (gap-audit mapped)
    // orig: sub_15553 exe 0xA953 (gap-audit mapped)
    // orig: sub_15666 exe 0xAA66 (gap-audit mapped)
    // orig: sub_1577E exe 0xAB7E (gap-audit mapped)
    // orig: sub_15A17 exe 0xAE17 (gap-audit mapped)
    // orig: sub_15A38 exe 0xAE38 (gap-audit mapped)
    // orig: sub_163C1 exe 0xB7C1 (gap-audit mapped)
    // orig: sub_163D5 exe 0xB7D5 (gap-audit mapped)
    // orig: sub_1762D exe 0xCA2D (gap-audit mapped)
    // orig: BindEventTile exe 0xADB8 matched; CopyText exe 0xA409 (strcpy of parameter 1's text to parameter 0's cell); the one-call handlers ClearPicture exe 0xAA2B, ContinuePrompt exe 0xAA3C, PassTime exe 0xAB68, StartFight exe 0xACFB,
    // AskYesNo exe 0xAD97, LockDoorFlag exe 0xB24E, ShowPicture exe 0xB325, PlaySound exe 0xB33B, PlayMusic exe 0xB351, WaitOrder exe 0xB776
    private void RegisterHandlers()
    {
        void On(ScriptOpcode opcode, Action handler) => _handlers[(int)opcode] = handler;

        On(ScriptOpcode.ClearCell, Zero);
        On(ScriptOpcode.DivideLong, () => Divide(CellWidth.Long));
        On(ScriptOpcode.DecrementByte, () => Step(CellWidth.Byte, -1));
        On(ScriptOpcode.DecrementWord, () => Step(CellWidth.Word, -1));
        On(ScriptOpcode.DecrementLong, () => Step(CellWidth.Long, -1));
        On(ScriptOpcode.IncrementByte, () => Step(CellWidth.Byte, 1));
        On(ScriptOpcode.IncrementWord, () => Step(CellWidth.Word, 1));
        On(ScriptOpcode.IncrementLong, () => Step(CellWidth.Long, 1));
        On(ScriptOpcode.CopyText, () => { GetParams(2); Memory.CopyText(_parameterCells[0], _parameterCells[1]); });
        On(ScriptOpcode.StoryStatus, GetStatus);
        On(ScriptOpcode.LineOfSight, GetLos);
        On(ScriptOpcode.NotAccumulator, () => Memory.Accumulator = Memory.Accumulator == 0 ? 1 : 0);
        On(ScriptOpcode.MultiplyLong, () => Combine(CellWidth.Long, (a, b) => unchecked(a * b)));
        On(ScriptOpcode.BranchTo, () => Ip = Eval());
        On(ScriptOpcode.CallLocal, () => PushIp(Eval()));
        On(ScriptOpcode.CallGlobal, CallGlobal);
        On(ScriptOpcode.ReturnLocal, ReturnLocal);
        On(ScriptOpcode.LoadCell, LoadCell);
        On(ScriptOpcode.CompareValues, Compare);
        On(ScriptOpcode.SetAccumulator, () => Memory.Accumulator = Eval());
        On(ScriptOpcode.ReturnGlobal, PopContext);
        On(ScriptOpcode.NegateNameId, () => Memory.Accumulator = unchecked(-Eval()));
        On(ScriptOpcode.NegateIdName, () => Memory.Accumulator = unchecked(-Eval()));
        On(ScriptOpcode.VisibleTrigger, () => VisibilityTrigger(1));
        On(ScriptOpcode.HiddenTrigger, () => VisibilityTrigger(2));
        On(ScriptOpcode.ClearVisibility, () => _world.ClearVisibility((short)Eval()));
        On(ScriptOpcode.TestBits, TestBits);
        On(ScriptOpcode.GrantExperience, Award);
        On(ScriptOpcode.GameRequest, Request);
        // orig: OpenShop exe 0xA962 (sub_15562, matched): one operand evaluated and passed to sub_74012 (the world's Shop service)
        On(ScriptOpcode.OpenShop, () => _world.Shop(Eval()));
        On(ScriptOpcode.SpawnActors, Clone);
        // orig: TraceSource exe 0x9961 (vm_trace_string, matched C): the trace flag 3781:032B is set, then the string operand is read
        On(ScriptOpcode.TraceSource, () => { Traced = true; ReadString(); });
        On(ScriptOpcode.CompareIf, IfCompare);
        On(ScriptOpcode.TraceVariable, TraceVariable);
        On(ScriptOpcode.CompareOr, OrElse);
        On(ScriptOpcode.ClearPicture, _text.ClearPicture);
        On(ScriptOpcode.ContinuePrompt, _text.Continue);
        On(ScriptOpcode.TraceLine, () => { Traced = true; Eval(); });
        On(ScriptOpcode.PassTime, () => _world.PassTime(Eval()));
        On(ScriptOpcode.ExitScript, SetStop);
        On(ScriptOpcode.SearchObjects, Search);
        On(ScriptOpcode.StartFight, () =>
        {
            if (Exercise.Observer is { } observe)
            {
                observe("fight", $"{_active.Type}:{_active.Chunk}");
            }
            _world.Fight();
            Stopped = true;
        });
        On(ScriptOpcode.AskYesNo, () => Memory.Accumulator = _text.YesNo() & 0xFF);
        On(ScriptOpcode.BeginIf, If);
        On(ScriptOpcode.BeginElse, Else);
        On(ScriptOpcode.LockDoorFlag, () => LockDoor = true);
        On(ScriptOpcode.ShowMenu, Menu);
        // orig: TraceParams exe 0x997B (vm_trace_params, matched C): the three parameters are read, then the trace flag 3781:032B is set
        On(ScriptOpcode.TraceParams, () => { GetParams(3); Traced = true; });
        On(ScriptOpcode.PrintText, PrintText);
        On(ScriptOpcode.PrintValue, PrintValue);
        On(ScriptOpcode.NewLine, _text.NewLine);
        On(ScriptOpcode.RandomNumber, Rand);
        On(ScriptOpcode.ShowPicture, () => _text.ShowPicture(Eval()));
        On(ScriptOpcode.PlaySound, () => _world.Sound(Eval()));
        On(ScriptOpcode.PlayMusic, () => _world.Music(Eval()));
        On(ScriptOpcode.EndCompare, () => _compareDepth = Leave(_compareDepth, "EndCompare"));
        On(ScriptOpcode.BeginWhile, While);
        On(ScriptOpcode.EndWhile, () => Ip = Eval());
        On(ScriptOpcode.EndIf, () => _ifDepth = Leave(_ifDepth, "EndIf"));
        On(ScriptOpcode.AddByte, () => Combine(CellWidth.Byte, (a, b) => a + b));
        On(ScriptOpcode.SubtractByte, () => Combine(CellWidth.Byte, (a, b) => a - b));
        On(ScriptOpcode.MultiplyByte, () => Combine(CellWidth.Byte, (a, b) => unchecked(a * b)));
        On(ScriptOpcode.DivideByte, () => Divide(CellWidth.Byte));
        On(ScriptOpcode.AddWord, () => Combine(CellWidth.Word, (a, b) => a + b));
        On(ScriptOpcode.SubtractWord, () => Combine(CellWidth.Word, (a, b) => a - b));
        On(ScriptOpcode.MultiplyWord, () => Combine(CellWidth.Word, (a, b) => unchecked(a * b)));
        On(ScriptOpcode.DivideWord, () => Divide(CellWidth.Word));
        On(ScriptOpcode.AddLong, () => Combine(CellWidth.Long, (a, b) => unchecked(a + b)));
        On(ScriptOpcode.SubtractLong, () => Combine(CellWidth.Long, (a, b) => unchecked(a - b)));
        On(ScriptOpcode.RangeBetween, GetRange);
        On(ScriptOpcode.BindEventTile, () => _world.BindEventTile((short)Eval()));
        On(ScriptOpcode.NextPartyMember, GetParty);
        On(ScriptOpcode.GiveItems, Give);
        On(ScriptOpcode.SetRecordField, SetRecord);
        On(ScriptOpcode.SetOtherObject, SetOther);
        On(ScriptOpcode.ReadText, ReadText);
        On(ScriptOpcode.NextHeldItem, NextHeldItem);
        On(ScriptOpcode.AttackList, () => KeyTrigger(TriggerList.Attack));
        On(ScriptOpcode.LookList, () => KeyTrigger(TriggerList.Look));
        On(ScriptOpcode.MoveTileList, () => TileTrigger(TriggerList.MoveTile));
        On(ScriptOpcode.DoorTileList, () => TileTrigger(TriggerList.DoorTile));
        On(ScriptOpcode.MoveBoxList, () => BoxTrigger(TriggerList.MoveBox));
        On(ScriptOpcode.DoorBoxList, () => BoxTrigger(TriggerList.DoorBox));
        On(ScriptOpcode.PickupList, () => KeyTrigger(TriggerList.Use));
        On(ScriptOpcode.UseList, () => KeyTrigger(TriggerList.DoorAction));
        On(ScriptOpcode.TalkList, () => KeyTrigger(TriggerList.Talk));
        On(ScriptOpcode.NoOrdersList, NoOrdersTrigger);
        On(ScriptOpcode.UseWithList, UseWithTrigger);
        foreach (var opcode in UnimplementedOpcodes)
        {
            On((ScriptOpcode)opcode, Unimplemented);
        }
        RegisterMovementHandlers();
        RegisterRollHandlers();
        RegisterTextHandlers();
        RegisterPartyHandlers();
        RegisterDamageHandlers();
        RegisterInputHandlers();
        RegisterSetvarHandler();
        RegisterTakeHandler();
    }

    /// <summary>The opcodes the original's table sends to its default handler.</summary>
    private static readonly byte[] UnimplementedOpcodes =
        [0x26, 0x4A, 0x4C, 0x4D, 0x4E, 0x53, 0x55, 0x56, 0x57, 0x60, 0x71, 0x72, 0x73, 0x74, 0x75];

    // orig: gpl default exe 0xBE1C (also run for opcodes above 0x80)
    // orig: sub_16A1C exe 0xBE1C (gap-audit mapped)
    private void Unimplemented()
    {
        InScript = -1;
        Stopped = true;
    }

    // orig: ClearCell exe 0xBCAD
    // orig: sub_168AD exe 0xBCAD (gap-audit mapped)
    private void Zero()
    {
        if (ZeroFollowsString)
        {
            ZeroFollowsString = false;
            return;
        }
        Unimplemented();
    }

    /// <summary>Increments and decrements through the first parameter's cell.</summary>
    // orig: DecrementByte exe 0xA327, gpl_word_dec exe 0xA346, gpl_long_dec exe 0xA365, IncrementByte exe 0xA385,
    // gpl_word_inc exe 0xA3A4, gpl_long_inc exe 0xA3C3
    private void Step(CellWidth width, int by)
    {
        GetParams(1);
        Memory.Write(_parameterCells[0], width, unchecked(Memory.Read(_parameterCells[0], width) + by));
    }

    /// <summary>cell op= P1, the cell read zero-extended for bytes and words and written back truncated.</summary>
    // orig: MultiplyLong exe 0xA6AB, AddByte..SubtractLong exe 0xBA92..0xBC6B
    // orig: sub_16692 exe 0xBA92 (gap-audit mapped)
    // orig: sub_166C5 exe 0xBAC5 (gap-audit mapped)
    // orig: sub_166F8 exe 0xBAF8 (gap-audit mapped)
    // orig: sub_1676A exe 0xBB6A (gap-audit mapped)
    // orig: sub_1679D exe 0xBB9D (gap-audit mapped)
    // orig: sub_167D0 exe 0xBBD0 (gap-audit mapped)
    // orig: sub_16842 exe 0xBC42 (gap-audit mapped)
    // orig: sub_1686B exe 0xBC6B (gap-audit mapped)
    private void Combine(CellWidth width, Func<int, int, int> op)
    {
        GetParams(2);
        Memory.Write(_parameterCells[0], width, op(Memory.Read(_parameterCells[0], width), _params[1]));
    }

    // orig: DivideLong exe 0xA2EC, DivideByte exe 0xBB2F, DivideWord exe 0xBC07 (32-bit idiv)
    // C: dividing by zero, or the long -2147483648 by -1, faults the original program; here both are fatal errors.
    // orig: sub_1672F exe 0xBB2F (gap-audit mapped)
    // orig: sub_16807 exe 0xBC07 (gap-audit mapped)
    private void Divide(CellWidth width)
    {
        GetParams(2);
        var value = Memory.Read(_parameterCells[0], width);
        var by = _params[1];
        if (by == 0 || (value == int.MinValue && by == -1))
        {
            throw new ScriptFatalException("Script divides by zero.");
        }
        Memory.Write(_parameterCells[0], width, value / by);
    }

    /// <summary>CallGlobal entry, chunk: calls a GPL chunk.</summary>
    // orig: CallGlobal exe 0xA719
    // orig: sub_15319 exe 0xA719 (gap-audit mapped)
    private void CallGlobal()
    {
        GetParams(2);
        SetContext((short)_params[1], _params[0], Gpl);
    }

    /// <summary>LoadCell value, variable: the value goes to the accumulator, then to the variable.</summary>
    // orig: LoadCell exe 0xA753
    private void LoadCell()
    {
        Memory.Accumulator = Eval();
        StoreDestination();
    }

    /// <summary>Reads a destination operand and stores the accumulator there.</summary>
    // orig: exe 0xCA67
    internal void StoreDestination()
    {
        int tag = ReadByte() & 0x7F;
        var twoBytes = (tag & VariableResolver.TwoByteIndex) != 0;
        if (twoBytes)
        {
            tag -= VariableResolver.TwoByteIndex;
        }
        if (tag >= 0x10)
        {
            StoreComplex(Memory.Accumulator);
            return;
        }
        int index = ReadByte();
        if (twoBytes)
        {
            index = (ushort)(index * 256 + ReadByte());
        }
        Memory.Store(tag, index, Memory.Accumulator);
    }

    /// <summary>Writes to a complex destination; objects 0..3 and 9999 and above (unsigned) are left alone.</summary>
    // orig: exe 0xC6FE, exe 0xC750
    private void StoreComplex(int value)
    {
        if (ReadComplexReference() is (var obj, var fields))
        {
            StoreObject(obj, fields, value);
        }
    }

    /// <summary>Writes a value at a field path of an object; objects 0..3 and 9999 and above (unsigned) are left alone.</summary>
    // orig: vm_store_complex_path exe 0xC750 matched
    private void StoreObject(int obj, byte[] fields, int value)
    {
        if ((ushort)obj < ObjectStore.NoObject && obj > LastReservedObject)
        {
            _objects.Write(obj, fields, value);
        }
    }

    /// <summary>Compare value: opens a case block on the value.</summary>
    // orig: CompareValues exe 0xA765
    // orig: sub_15365 exe 0xA765 (gap-audit mapped)
    private void Compare()
    {
        Memory.Accumulator = Eval();
        if (++_compareDepth >= MaxCompareDepth)
        {
            throw new ScriptFatalException("Script Compare blocks nest deeper than 8.");
        }
        _caseMatched[_compareDepth] = false;
        _compareValues[_compareDepth] = Memory.Accumulator;
    }

    /// <summary>CompareIf case, next: runs the case when it equals the compared value, else jumps to the next.</summary>
    // orig: CompareIf exe 0xA7CD
    // orig: sub_153CD exe 0xA7CD (gap-audit mapped)
    private void IfCompare()
    {
        GetParams(2);
        if (_compareValues[_compareDepth] != _params[0])
        {
            Ip = _params[1];
        }
        else
        {
            _caseMatched[_compareDepth] = true;
        }
    }

    /// <summary>CompareOr end: after a matched case, jumps to the block's end.</summary>
    // orig: CompareOr exe 0xA830
    // orig: sub_15430 exe 0xA830 (gap-audit mapped)
    private void OrElse()
    {
        var end = Eval();
        if (_caseMatched[_compareDepth])
        {
            Ip = end;
        }
    }

    /// <summary>If else: the condition is the accumulator; when it is zero, jumps to the else part.</summary>
    // orig: BeginIf exe 0xB0DB
    // C: the truth kept for Else is the accumulator's low byte, so a condition of 256 runs both parts.
    // orig: sub_15CDB exe 0xB0DB (gap-audit mapped)
    private void If()
    {
        GetParams(1);
        if (++_ifDepth >= MaxIfDepth)
        {
            throw new ScriptFatalException("Script If blocks nest deeper than 32.");
        }
        _ifTruth[_ifDepth] = (byte)Memory.Accumulator;
        if (Memory.Accumulator == 0)
        {
            Ip = _params[0];
        }
    }

    /// <summary>Else end: when the If part ran, jumps past the else part.</summary>
    // orig: BeginElse exe 0xB141
    // orig: sub_15D41 exe 0xB141 (gap-audit mapped)
    private void Else()
    {
        GetParams(1);
        if (_ifTruth[_ifDepth] != 0)
        {
            Ip = _params[0];
        }
    }

    /// <summary>While end: the condition is the accumulator; when it is zero, jumps past the loop.</summary>
    // orig: BeginWhile exe 0xB793, EndWhile exe 0xB7C1
    // orig: sub_16393 exe 0xB793 (gap-audit mapped)
    private void While()
    {
        GetParams(1);
        if (Memory.Accumulator == 0)
        {
            Ip = _params[0];
        }
    }

    // orig: EndIf exe 0xB7D5, EndCompare exe 0xA86B (sub_163D5, sub_1546B matched): the depth byte less one; below 0 sub_74EE7 (Fatal: ScriptBlockError.Report),
    // and the depth stays below 0; without the handler the run ends with ScriptFatalException
    private int Leave(int depth, string what)
    {
        if (--depth >= 0)
        {
            return depth;
        }
        if (Fatal is null)
        {
            throw new ScriptFatalException($"Script {what} closes a block it did not open.");
        }
        Fatal(SetStop);
        return depth;
    }

    // orig: TestBits exe 0xA5A3
    // orig: sub_151A3 exe 0xA5A3 (gap-audit mapped)
    private void TestBits()
    {
        GetParams(2);
        Memory.Accumulator = (_params[0] & _params[1]) == _params[1] ? 1 : 0;
    }

    // orig: vm_trace_var exe 0xCA47 matched
    // orig: sub_1561C exe 0xAA1C (gap-audit mapped)
    // orig: sub_17647 exe 0xCA47 (gap-audit mapped)
    private void TraceVariable()
    {
        Traced = true;
        Eval();
        Eval();
        ReadString();
    }

    /// <summary>Request kind, target, a, b: asks the game; the answer's low word is the accumulator.</summary>
    // orig: GameRequest exe 0xA978
    private void Request()
    {
        GetParams(4);
        Memory.Accumulator = (ushort)_world.Request((short)_params[0], (short)_params[1], _params[2], _params[3]);
    }

    /// <summary>Clone template, count, x, y, class, search: creates actors; the accumulator is how many, as a byte.</summary>
    // orig: SpawnActors exe 0xA9C1 (named symbolic assembly) calls clone_many exe 0xCC27 with P0..P3 as words and P4, P5 as bytes
    private void Clone()
    {
        GetParams(6);
        Memory.Accumulator = (byte)_world.Clone((short)_params[0], (short)_params[1], (short)_params[2], (short)_params[3],
            (byte)_params[4], (byte)_params[5]);
    }

    /// <summary>Runs the debug trace opcodes that may precede an operand, so a traced script reads the same operands.</summary>
    // orig: vm_trace_prefix exe 0x98E4 matched
    internal void TracePrefix()
    {
        while (Peek(0) is (byte)ScriptOpcode.TraceSource or (byte)ScriptOpcode.TraceVariable or (byte)ScriptOpcode.TraceLine or (byte)ScriptOpcode.TraceParams)
        {
            LastOpcode = ReadByte();
            Dispatch(LastOpcode);
        }
    }

    /// <summary>NextPartyMember previous: the next party member, in name slot 0x28 and the accumulator (sign-extended).</summary>
    // orig: NextPartyMember exe 0xAC38 matched
    private void GetParty()
    {
        var member = (short)_world.NextPartyMember((short)Eval());
        Names.Write(ScriptNameSlot.PartyMember, member);
        Memory.Accumulator = member;
    }

    /// <summary>
    /// SetOtherObject object: name slot 0x2C becomes the object (a negative id or 9999 is looked up first); the accumulator
    /// is 1, or 0 when the lookup found nothing (the slot is then unchanged).
    /// </summary>
    // orig: SetOtherObject exe 0xB065
    // C: a nonnegative value other than 9999 is taken as a handle unchecked, its low word stored
    private void SetOther()
    {
        var value = Eval();
        if (value < 0 || value == ObjectStore.NoObject)
        {
            value = (short)_objects.Find((short)value);
            if (value == ObjectStore.NoObject)
            {
                Memory.Accumulator = 0;
                return;
            }
        }
        Names.Write(ScriptNameSlot.OtherObject, (short)value);
        Memory.Accumulator = 1;
    }

    /// <summary>StoryStatus id: the status the game recorded for a character, as a signed value.</summary>
    // orig: StoryStatus exe 0xAD73 matched (the accumulator is the answer of sub_2A356 on the id's low word)
    private void GetStatus() => Memory.Accumulator = _world.RecordedStatus((short)Eval());

    /// <summary>LineOfSight source, selector, radius: 1 when a selected object other than the source is in range and in sight, else 0.</summary>
    // orig: LineOfSight exe 0xA5F4 (symbolic assembly: P0 and P1 as words, P2 as a byte; the answer is a byte)
    private void GetLos()
    {
        GetParams(3);
        Memory.Accumulator = (byte)_world.LineOfSight((short)_params[0], (short)_params[1], (byte)_params[2]);
    }

    /// <summary>GetRange source, selector: the distance to the nearest selected object, as an unsigned word.</summary>
    // orig: RangeBetween exe 0xA672 matched
    private void GetRange()
    {
        GetParams(2);
        Memory.Accumulator = (ushort)_world.GetRange((short)_params[0], (short)_params[1]);
    }

    /// <summary>PrintText mode, text: prints the text at the second parameter's result cell.</summary>
    // orig: PrintText exe 0xB274
    private void PrintText()
    {
        GetParams(2);
        _text.Print(Memory.Text(_parameterCells[1]), (byte)_params[0]);
    }

    // orig: PrintValue exe 0xB2A3
    private void PrintValue()
    {
        GetParams(2);
        _text.PrintValue(_params[1], (byte)_params[0]);
    }

    /// <summary>Rand n: a random number in 0..n, as rand() * (n + 1) / 32768 in a signed word.</summary>
    // orig: RandomNumber exe 0xB2E3
    // orig: sub_15EE3 exe 0xB2E3 (gap-audit mapped)
    private void Rand()
    {
        var r = _rand();
        Memory.Accumulator = (short)(unchecked(r * (Eval() + 1)) / BorlandRandom.Range);
    }
}
