using DarkSun.Core.World;

namespace DarkSun.Core.Scripting;

/// <summary>
/// Starting the script machine up: the trigger pool with its free list, the global storage cleared, the machine allowed to run
/// (the gate 2), and the master script 99 run once. When that script does not end normally the machine is shut down again.
/// </summary>
// orig: vm_initialize_and_run_master99 sub_5DAA0 exe 0x52EB0 (named symbolic assembly, the maintainers' notes (not published));
// the allocator it calls (exe 0x53101) and the gate cells 377C:000B and 377C:0009 are the host's memory and this class's state
// DIVERGENCE: the allocations (the trigger pool of 13-byte records, the 101 + 400 + 80 + 420 bytes of global storage, the local storage and
// the arenas) cannot fail here, so the original's failure exits (they free what was allocated and return -1) are not taken; the
// local storage and arenas are the machine's own. The in-script cell (377C:0009) is set to -1 by the original before the run and is
// 1 or -1 after it; the machine sets it to 1 itself when a run starts, so only its value after the run is read
public sealed class ScriptBoot(ScriptMachine machine)
{
    /// <summary>The gate value that lets scripts run.</summary>
    public const int Open = 2;

    /// <summary>The gate value after a failed start.</summary>
    public const int Closed = -1;

    /// <summary>The master script the start runs (MAS 99, entry 0).</summary>
    public const int MasterScript = 99;

    /// <summary>
    /// The gate: 0 before the machine starts, -1 while it starts or after a start failed, 2 once it runs; scripts run only at 2.
    /// </summary>
    // orig: word 377C:000B
    public int Gate { get; private set; }

    /// <summary>The trigger pool of the last start that made one, every node on the free list.</summary>
    // orig: the pool DS:42CC with the free head 3781:032D = 0 and the link of every node set to the next, the last one to -1
    public TriggerTable? Triggers { get; private set; }

    /// <summary>The size of the compare, string and cache arenas the last start was given.</summary>
    // orig: dword 3781:0313 (the argument's word, zero-extended)
    public int ArenaSize { get; private set; }

    /// <summary>
    /// Starts the machine unless it already runs: allocates the trigger pool for a number of nodes, clears the global storage, opens the
    /// gate, runs MAS 99 entry 0 and checks that it ended normally. Returns the gate: 2, or -1 when the master script did not end normally
    /// (the pool is dropped); a machine that already runs is left alone and its gate returned.
    /// </summary>
    /// <param name="triggerCapacity">the number of trigger nodes (the main call asks for 200)</param>
    /// <param name="arenaSize">the size of the arenas (the main call asks for 10,000)</param>
    // orig: sub_5DAA0 exe 0x52EB0: a gate above 0 returns at once; the pool size is the product of the count and 13 in a word
    // C: the gate is tested as a signed word; the arena size is read as an unsigned word
    public int Initialize(int triggerCapacity, int arenaSize)
    {
        if (Gate > 0)
        {
            return Gate;
        }
        Gate = Closed;
        Triggers = new TriggerTable((ushort)triggerCapacity);
        ClearGlobals(machine.Variables);
        ArenaSize = (ushort)arenaSize;
        Gate = Open;
        machine.Run(MasterScript, 0, ScriptMachine.Mas);
        if (machine.InScript != 1)
        {
            Gate = Closed;
            Triggers = null;
        }
        return Gate;
    }

    /// <summary>The result of the first start, kept for good; 0 before anything asked for the session.</summary>
    // orig: word DS:15E4
    public short SessionResult { get; private set; }

    /// <summary>
    /// The machine's session: the first call starts the machine with 200 trigger nodes and arenas of 10,000 bytes and keeps what the
    /// start answered; every later call answers the same, even a failed start (-1), without starting again.
    /// </summary>
    // orig: sub_73A18 exe 0x6A688 (matched C, overlay 173, far entry 4251:00C0): the word DS:15E4 is tested against 0 and set from
    // sub_5DAA0(0xC8, 0x2710)
    public short Session()
    {
        if (SessionResult == 0)
        {
            SessionResult = (short)Initialize(200, 10000);
        }
        return SessionResult;
    }

    // orig: the allocation of the global storage zeroes its 101 flag bytes, 400 word bytes, 80 long bytes and 420 string bytes
    private static void ClearGlobals(ScriptVariables variables)
    {
        Array.Clear(variables.GlobalFlags);
        Array.Clear(variables.GlobalWords);
        Array.Clear(variables.GlobalLongs);
        Array.Clear(variables.GlobalStrings);
    }
}
